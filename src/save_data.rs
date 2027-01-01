// 子モジュールが `use super::*` で使う。
use std::fmt::Write as _;
use std::fs::File;
use std::io::{self, BufReader, Read, Seek};
use std::path::Path;
use zip::ZipArchive;
mod clean;
mod garage_trial;
mod vehicle_trial;
pub use vehicle_trial::{
    citizen_categories, compare_creatures, count_entities, inspect_people_trial,
    inspect_vehicle_trial, job_market, moving_away_report, path_demand, probe_components,
    rekey_manifest, save_sizes, write_people_trial, write_vehicle_trial,
};
mod position;
mod stride;
pub use clean::{CleanupPlan, clean_save, preview_cleanup};
pub use garage_trial::{inspect_garage_trial, write_garage_trial};
pub use position::{
    DestinationReport, PositionGrid, PositionRegion, PositionReport, inspect_destinations,
    inspect_positions, write_position_trial, write_unspawned_trial,
};

#[cfg(test)]
mod remap_tests;

const ZSTD_MAGIC: [u8; 4] = [0x28, 0xb5, 0x2f, 0xfd];
const MAX_HEADER: usize = 64 * 1024;
const MAX_TABLE: usize = 16 * 1024 * 1024;
const MAX_FRAME: usize = 256 * 1024 * 1024;
const HOUSEHOLD_KIND: u8 = 1 << 4;

const KINDS: [&str; 4] = [
    "Game.Vehicles.Vehicle",
    "Game.Vehicles.ParkedCar",
    "Game.Creatures.Human",
    "Game.Citizens.Citizen",
];

const REFERENCE_FIELDS: [(&str, usize); 3] = [
    ("Game.Creatures.CurrentVehicle", 8),
    ("Game.Citizens.CurrentTransport", 4),
    ("Game.Common.Owner", 4),
];

struct Component {
    name: String,
    flag: u8,
    kind: u8,
    reference: Option<usize>,
    optional_link: bool,
}

struct Archetype {
    start: u64,
    count: u32,
    kinds: u8,
    types: Vec<usize>,
}

#[derive(Default)]
struct ReferenceStats {
    humans: u64,
    invalid: u64,
}

pub struct Report {
    pub counts: [u64; 4],
    references: [ReferenceStats; 3],
}

impl Report {
    /// 参照の型ごと（CurrentVehicle・CurrentTransport・Owner の順）の、人物の実体を指す参照の数。
    #[cfg(test)]
    pub(crate) fn human_references(&self) -> [u64; 3] {
        std::array::from_fn(|i| self.references[i].humans)
    }
}

pub fn analyze(reader: impl Read) -> Result<Report, String> {
    let (mut reader, types, archetypes) = read_layout(reader)?;
    let mut report = Report {
        counts: [0; 4],
        references: Default::default(),
    };

    for (index, row) in archetypes.iter().enumerate() {
        for (kind, count) in report.counts.iter_mut().enumerate() {
            if row.kinds & (1 << kind) != 0 {
                *count += u64::from(row.count);
            }
        }
        // 参照を持たないアーキタイプもフレームの長さと形式を確認して読み飛ばす。
        let result = if row.types.iter().any(|&id| types[id].reference.is_some()) {
            read_next_frame(&mut reader, MAX_FRAME).and_then(|frame| {
                read_references(&frame, row, &types, &archetypes, &mut report.references)
            })
        } else {
            skip_frame(&mut reader)
        };
        result.map_err(|e| format!("アーキタイプ {index}: {e}"))?;
    }
    Ok(report)
}

type SaveLayout<R> = (BufReader<R>, Vec<Component>, Vec<Archetype>);

/// 先頭の型表・システム表・アーキタイプ表を読む。返す reader は最初の行のフレームを指す。
fn read_layout<R: Read>(reader: R) -> Result<SaveLayout<R>, String> {
    let mut reader = BufReader::new(reader);
    let header = find_first_frame(&mut reader)?;
    let types = parse_types(&read_frame(&mut reader, header, MAX_TABLE)?)?;
    validate_systems(&read_next_frame(&mut reader, MAX_TABLE)?)?;
    let rows = parse_archetypes(&read_next_frame(&mut reader, MAX_TABLE)?, &types)?;
    Ok((reader, types, rows))
}

fn extract<R: Read + Seek>(zip: &mut ZipArchive<R>, name: &str) -> Result<Vec<u8>, String> {
    let mut data = Vec::new();
    zip.by_name(name)
        .map_err(|e| e.to_string())?
        .read_to_end(&mut data)
        .map_err(|e| e.to_string())?;
    Ok(data)
}

/// `.cok` から展開した SaveGameData を読み出す。
fn read_save_data(input: &Path) -> Result<Vec<u8>, String> {
    let file = File::open(input).map_err(|e| e.to_string())?;
    let mut zip = ZipArchive::new(file).map_err(|e| e.to_string())?;
    let name = crate::archive::find_entry_name(&zip, ".SaveGameData")
        .ok_or("SaveGameData がありません")?;
    extract(&mut zip, &name)
}

// セーブによってヘッダーの長さが異なる。Zstdの直前にある2つのサイズから最初の表を読む。
fn find_first_frame(reader: &mut impl Read) -> Result<FrameHeader, String> {
    let mut window = read_array::<12>(reader)?;
    for _ in 0..MAX_HEADER {
        if window[8..] == ZSTD_MAGIC {
            let header = FrameHeader::from_bytes(window[..8].try_into().unwrap());
            if header.raw > 0 && header.raw <= MAX_TABLE && (4..=MAX_TABLE).contains(&header.packed)
            {
                return Ok(header);
            }
        }
        window.rotate_left(1);
        window[11] = read_array::<1>(reader)?[0];
    }
    Err("対応する Zstandard 型テーブルが見つかりません".into())
}

struct FrameHeader {
    raw: usize,
    packed: usize,
}

impl FrameHeader {
    fn from_bytes(bytes: [u8; 8]) -> Self {
        Self {
            raw: u32::from_le_bytes(bytes[..4].try_into().unwrap()) as usize,
            packed: u32::from_le_bytes(bytes[4..].try_into().unwrap()) as usize,
        }
    }

    fn read(reader: &mut impl Read) -> Result<Self, String> {
        Ok(Self::from_bytes(read_array(reader)?))
    }

    fn validate(&self, limit: usize) -> Result<(), String> {
        if self.raw == 0 && self.packed == 0 {
            return Ok(());
        }
        if self.raw == 0 || self.raw > limit || !(4..=limit).contains(&self.packed) {
            return Err(format!(
                "未対応のバッファサイズ ({}, {})",
                self.raw, self.packed
            ));
        }
        Ok(())
    }
}

fn read_next_frame(reader: &mut impl Read, limit: usize) -> Result<Vec<u8>, String> {
    let header = FrameHeader::read(reader)?;
    if header.packed == 0 && header.raw == 0 {
        return Ok(Vec::new());
    }
    if read_array::<4>(reader)? != ZSTD_MAGIC {
        return Err("未対応の内部圧縮形式です".into());
    }
    read_frame(reader, header, limit)
}

fn read_frame(
    reader: &mut impl Read,
    header: FrameHeader,
    limit: usize,
) -> Result<Vec<u8>, String> {
    header.validate(limit)?;
    let mut bytes = vec![0; header.packed];
    bytes[..4].copy_from_slice(&ZSTD_MAGIC);
    reader
        .read_exact(&mut bytes[4..])
        .map_err(|e| e.to_string())?;
    let data = zstd::bulk::decompress(&bytes, header.raw).map_err(|e| e.to_string())?;
    if data.len() != header.raw {
        return Err("展開サイズがヘッダーと一致しません".into());
    }
    Ok(data)
}

fn skip_frame(reader: &mut impl Read) -> Result<(), String> {
    let header = FrameHeader::read(reader)?;
    header.validate(MAX_FRAME)?;
    if header.packed == 0 {
        return Ok(());
    }
    if read_array::<4>(reader)? != ZSTD_MAGIC {
        return Err("未対応の内部圧縮形式です".into());
    }
    let remaining = (header.packed - 4) as u64;
    let skipped =
        io::copy(&mut reader.take(remaining), &mut io::sink()).map_err(|e| e.to_string())?;
    if skipped != remaining {
        return Err("圧縮バッファが途中で終わっています".into());
    }
    Ok(())
}

fn read_array<const N: usize>(reader: &mut impl Read) -> Result<[u8; N], String> {
    let mut bytes = [0; N];
    reader.read_exact(&mut bytes).map_err(|e| e.to_string())?;
    Ok(bytes)
}

fn bytes<'a>(data: &mut &'a [u8], size: usize) -> Result<&'a [u8], String> {
    let (head, rest) = data
        .split_at_checked(size)
        .ok_or("レコードが途中で終わっています")?;
    *data = rest;
    Ok(head)
}

fn uint(data: &mut &[u8]) -> Result<u32, String> {
    Ok(u32::from_le_bytes(read_array(data)?))
}

fn sized_bytes<'a>(data: &mut &'a [u8]) -> Result<&'a [u8], String> {
    let size = uint(data)? as usize;
    bytes(data, size)
}

fn require_end(data: &[u8]) -> Result<(), String> {
    if data.is_empty() {
        Ok(())
    } else {
        Err("レコード末尾に未解釈のデータがあります".into())
    }
}

fn parse_types(mut data: &[u8]) -> Result<Vec<Component>, String> {
    let count = uint(&mut data)?;
    let mut components = Vec::new();
    let mut known_kinds = 0;
    for _ in 0..count {
        let mut record = sized_bytes(&mut data)?;
        let flag = bytes(&mut record, 1)?[0];
        let name = std::str::from_utf8(sized_bytes(&mut record)?).map_err(|e| e.to_string())?;
        let name = name
            .split_once(',')
            .ok_or("型のアセンブリ名がありません")?
            .0;
        require_end(record)?;
        let kind = KINDS.iter().position(|n| *n == name).map_or(0, |i| 1 << i)
            | if name == "Game.Citizens.Household" {
                HOUSEHOLD_KIND
            } else {
                0
            };
        known_kinds |= kind;
        let reference = REFERENCE_FIELDS.iter().position(|(n, _)| *n == name);
        if reference.is_some() && flag != 2 {
            return Err(format!("未対応の参照型です ({name}, フラグ {flag})"));
        }
        let optional_link = matches!(
            name,
            "Game.Citizens.CurrentTransport" | "Game.Creatures.GroupMember"
        );
        components.push(Component {
            name: name.to_owned(),
            flag,
            kind,
            reference,
            optional_link,
        });
    }
    require_end(data)?;
    if known_kinds == 0 {
        return Err("対応する SaveGameData 型テーブルではありません".into());
    }
    Ok(components)
}

/// システム表を検査し、アセンブリ名を除いたシステム名を保存順に返す。
fn validate_systems(mut data: &[u8]) -> Result<Vec<&str>, String> {
    let count = uint(&mut data)?;
    let mut names = Vec::new();
    for _ in 0..count {
        let mut record = sized_bytes(&mut data)?;
        let name = std::str::from_utf8(sized_bytes(&mut record)?).map_err(|e| e.to_string())?;
        names.push(name.split_once(',').map_or(name, |(name, _)| name));
        require_end(record)?;
    }
    require_end(data)?;
    Ok(names)
}

fn parse_archetypes(mut data: &[u8], types: &[Component]) -> Result<Vec<Archetype>, String> {
    let count = uint(&mut data)?;
    let mut rows = Vec::new();
    let mut start = 0;
    for _ in 0..count {
        let mut record = sized_bytes(&mut data)?;
        let count = uint(&mut record)?;
        let type_count = uint(&mut record)?;
        let mut ids = Vec::new();
        let mut kinds = 0;
        for _ in 0..type_count {
            let id = uint(&mut record)? as usize;
            kinds |= types.get(id).ok_or("コンポーネント番号が範囲外です")?.kind;
            ids.push(id);
        }
        require_end(record)?;
        rows.push(Archetype {
            start,
            count,
            kinds,
            types: ids,
        });
        start += u64::from(count);
        // 保存IDは32ビットで扱うので、超える件数は壊れた表とみなす。
        if start > u64::from(u32::MAX) {
            return Err("保存IDの範囲を超えています".into());
        }
    }
    require_end(data)?;
    Ok(rows)
}

fn read_references(
    mut data: &[u8],
    row: &Archetype,
    types: &[Component],
    archetypes: &[Archetype],
    references: &mut [ReferenceStats; 3],
) -> Result<(), String> {
    for &id in &row.types {
        let component = &types[id];
        // フラグ1は型一覧に載るが、アーキタイプにペイロードを持たない。
        if component.flag == 1 {
            continue;
        }
        let block = sized_bytes(&mut data)?;
        if let Some(index) = component.reference {
            let (name, stride) = REFERENCE_FIELDS[index];
            if block.len() % stride != 0 || block.len() / stride != row.count as usize {
                return Err(format!("{name} の参照レコードが想定サイズと一致しません"));
            }
            for value in block.chunks_exact(stride) {
                let target = u32::from_le_bytes(value[..4].try_into().unwrap());
                references[index].record(target, archetypes);
            }
        }
    }
    require_end(data)
}

impl ReferenceStats {
    fn record(&mut self, target: u32, rows: &[Archetype]) {
        if target == u32::MAX {
            return;
        }
        let id = u64::from(target);
        // 保存IDはアーキタイプ順に並ぶ。開始IDの重複は0件の行で起こりうる。
        let pos = rows.partition_point(|row| row.start <= id);
        let Some(row) = pos
            .checked_sub(1)
            .and_then(|i| rows.get(i))
            .filter(|row| id < row.start + u64::from(row.count))
        else {
            self.invalid += 1;
            return;
        };
        // 車両でもある実体は車両とみなす。
        if row.kinds & 1 == 0 && row.kinds & (1 << 2) != 0 {
            self.humans += 1;
        }
    }
}
