//! 書き出しの失敗で残骸を作らないことと、欠けた参照記録を通さないことを、小さな入力で確かめる。

use super::*;
use std::fs;
use std::path::PathBuf;

const IDS: [&str; 4] = [
    "0000000000000000000000000000000a",
    "0000000000000000000000000000000b",
    "0000000000000000000000000000000c",
    "0000000000000000000000000000000d",
];
const DATA_ID: &str = "11111111111111111111111111111111";
const TEXTURE_ID: &str = "22222222222222222222222222222222";
const META_ID: &str = "3333333333333333333333333333abcd";

/// テストごとの作業フォルダー。失敗しても片付ける。
struct Workspace(PathBuf);

impl Workspace {
    fn new(name: &str) -> Self {
        let path =
            std::env::temp_dir().join(format!("cok-inspector-{name}-{}", std::process::id()));
        fs::create_dir_all(&path).unwrap();
        let mut zip = ZipWriter::new(File::create(path.join("in.cok")).unwrap());
        let meta = format!("{DATA_ID} {TEXTURE_ID}");
        for (name, bytes) in [
            ("s.SaveGameData", "data"),
            ("s.SaveGameData.cid", DATA_ID),
            ("s.SaveGameMetadata", meta.as_str()),
            ("s.SaveGameMetadata.cid", META_ID),
            ("s.Texture", "texture"),
            ("s.Texture.cid", TEXTURE_ID),
        ] {
            zip.start_file(name, SimpleFileOptions::default()).unwrap();
            zip.write_all(bytes.as_bytes()).unwrap();
        }
        zip.finish().unwrap();
        Self(path)
    }

    fn path(&self, name: &str) -> PathBuf {
        self.0.join(name)
    }

    fn copy(&self, ids: [&str; 4]) -> Result<(), String> {
        write_save_copy(&self.path("in.cok"), &self.path("out.cok"), ids, |raw| {
            Ok(raw.to_vec())
        })
    }
}

impl Drop for Workspace {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}

#[test]
fn existing_outputs_are_kept_and_input_is_unchanged() {
    for existing in ["out.cok", "out.cok.cid"] {
        let work = Workspace::new(existing);
        let input = fs::read(work.path("in.cok")).unwrap();
        fs::write(work.path(existing), "keep").unwrap();
        assert!(work.copy(IDS).is_err());
        assert_eq!(fs::read(work.path(existing)).unwrap(), b"keep");
        assert_eq!(fs::read_dir(&work.0).unwrap().count(), 2);
        assert_eq!(fs::read(work.path("in.cok")).unwrap(), input);
    }
}

#[test]
fn failure_after_creating_the_save_leaves_no_partial_output() {
    // 存在確認の後で .cid が現れた状況を作り、.cok の作成後に失敗させる。
    let work = Workspace::new("partial");
    let result = write_save_copy(&work.path("in.cok"), &work.path("out.cok"), IDS, |raw| {
        fs::write(work.path("out.cok.cid"), "keep").unwrap();
        Ok(raw.to_vec())
    });
    assert!(result.is_err());
    assert!(!work.path("out.cok").exists());
    assert_eq!(fs::read(work.path("out.cok.cid")).unwrap(), b"keep");

    // 書き込みの途中で失敗した場合も、作ったファイルは残さない。
    let path = work.path("half");
    let result = create_file(&path, |mut file| {
        file.write_all(b"half").unwrap();
        Err("失敗".into())
    });
    assert_eq!(result, Err("失敗".into()));
    assert!(!path.exists());
}

#[test]
fn asset_ids_must_differ_ignoring_case_and_not_be_zero() {
    let work = Workspace::new("ids");
    let zero = "00000000000000000000000000000000";
    let upper = IDS[0].to_uppercase();
    for ids in [
        [IDS[0], IDS[0], IDS[2], IDS[3]],
        [IDS[0], &upper, IDS[2], IDS[3]],
        [zero, IDS[1], IDS[2], IDS[3]],
        // 既存の ID と同じ新規 ID は、metadata の置換が連鎖して参照が壊れる。
        [IDS[0], TEXTURE_ID, IDS[2], IDS[3]],
        [IDS[0], IDS[1], IDS[2], DATA_ID],
        [&META_ID.to_uppercase(), IDS[1], IDS[2], IDS[3]],
    ] {
        assert!(work.copy(ids).is_err(), "{ids:?}");
        assert!(!work.path("out.cok").exists());
    }
    work.copy(IDS).unwrap();
    assert_eq!(
        fs::read_to_string(work.path("out.cok.cid")).unwrap(),
        IDS[0]
    );
}

#[test]
fn output_without_the_cok_extension_is_rejected() {
    let work = Workspace::new("extension");
    for name in ["out", "out.zip", "out.cok.bak"] {
        let output = work.path(name);
        let result = write_save_copy(&work.path("in.cok"), &output, IDS, |raw| Ok(raw.to_vec()));
        assert!(result.is_err(), "{name}");
        assert_eq!(fs::read_dir(&work.0).unwrap().count(), 1, "{name}");
    }
    let output = work.path("out.COK");
    write_save_copy(&work.path("in.cok"), &output, IDS, |raw| Ok(raw.to_vec())).unwrap();
}

#[test]
fn unexpected_entries_are_rejected() {
    let work = Workspace::new("extra");
    let file = OpenOptions::new()
        .read(true)
        .write(true)
        .open(work.path("in.cok"))
        .unwrap();
    let mut zip = ZipWriter::new_append(file).unwrap();
    zip.start_file("s.Extra", SimpleFileOptions::default())
        .unwrap();
    zip.finish().unwrap();
    assert!(work.copy(IDS).is_err());
    assert!(!work.path("out.cok").exists());
}

fn ids(values: &[i32]) -> Vec<u8> {
    values.iter().flat_map(|v| v.to_le_bytes()).collect()
}

#[test]
fn missing_records_are_detected() {
    // 保存ID 2・3 を削除するので、4 は 2 に詰まる。
    let remap = EntityRemap::from_archetypes([(2, false), (2, true), (2, false)]).unwrap();
    let types = [Component {
        name: "Game.Common.Owner".into(),
        flag: 2,
        kind: 0,
        reference: Some(2),
        optional_link: false,
    }];
    let row = Archetype {
        start: 0,
        count: 2,
        kinds: 0,
        types: vec![0],
    };
    let frame = |values: &[i32]| [ids(&[values.len() as i32 * 4]), ids(values)].concat();
    let check =
        |after: &[i32]| check_references(&row, &types, &frame(&[1, 4]), &frame(after), &remap);
    assert_eq!(check(&[1, 2]), Ok(()));
    assert!(check(&[1, 4]).is_err());

    let city = "Game.Simulation.CitySystem";
    assert!(check_system_frame(city, &[], &[], 0, &remap).is_err());
    assert_eq!(check_system_frame(city, &[], &[], 1, &remap), Ok(()));
    assert_eq!(
        check_system_frame("Game.Simulation.TaxSystem", &[], &[], 0, &remap),
        Ok(())
    );

    // 長さ、件数1、キー4、送り主（参照4・種類・名前・引数なし）、リンクなし。
    let chirps = |key, sender| ids(&[28, 1, key, sender, 0, 0, 0, 0]);
    let check = |after: Vec<u8>| {
        check_system_frame(
            "Game.UI.InGame.ChirpLinkSystem",
            &chirps(4, 4),
            &after,
            1,
            &remap,
        )
    };
    assert_eq!(check(chirps(2, 2)), Ok(()));
    assert!(check(chirps(2, 4)).is_err());
}

const HUMAN: &str = "Game.Creatures.Human";
const CITIZEN: &str = "Game.Citizens.Citizen";
const TRANSPORT: &str = "Game.Citizens.CurrentTransport";
const GROUP_MEMBER: &str = "Game.Creatures.GroupMember";

/// 長さを先頭に付けた1項目。表のレコードもコンポーネントの領域もこの形。
fn sized(bytes: &[u8]) -> Vec<u8> {
    [&(bytes.len() as u32).to_le_bytes()[..], bytes].concat()
}

fn table(records: &[Vec<u8>]) -> Vec<u8> {
    let mut out = (records.len() as u32).to_le_bytes().to_vec();
    for record in records {
        out.extend(sized(record));
    }
    out
}

/// 型表・空のシステム表・アーキタイプ表・行のフレームだけの SaveGameData。
fn save_data(types: &[(u8, &str)], rows: &[(u32, Vec<usize>, Vec<u8>)]) -> Vec<u8> {
    let types: Vec<_> = types
        .iter()
        .map(|&(flag, name)| [vec![flag], sized(format!("{name}, Game").as_bytes())].concat())
        .collect();
    let mut archetypes = (rows.len() as u32).to_le_bytes().to_vec();
    for (count, ids, _) in rows {
        put_archetype(&mut archetypes, *count, ids);
    }
    let mut data = Vec::new();
    for frame in [&table(&types), &table(&[]), &archetypes]
        .into_iter()
        .chain(rows.iter().map(|(_, _, frame)| frame))
    {
        // ペイロードの無い行は、圧縮せずサイズ 0 の組だけを持つ。
        if frame.is_empty() {
            data.extend_from_slice(&[0; 8]);
        } else {
            put_frame(&mut data, frame).unwrap();
        }
    }
    data
}

/// 各フレーム内の指定位置にある参照を記録した状態。
fn trace(references: &[(&[u8], u32, i32)]) -> Trace {
    let mut refs: HashMap<_, Vec<_>> = HashMap::new();
    for &(frame, offset, id) in references {
        let frame = FrameKey::for_payload(frame).unwrap();
        refs.entry(frame)
            .or_default()
            .push(CapturedReference { frame, offset, id });
    }
    Trace {
        refs,
        strides: HashMap::new(),
        aliases: HashMap::new(),
        visited: HashSet::new(),
        applied: 0,
    }
}

/// 出力の各行の件数・型番号・フレーム。
fn read_rows(data: &[u8]) -> Vec<(u32, Vec<usize>, Vec<u8>)> {
    let (mut reader, _, rows) = read_layout(data).unwrap();
    rows.into_iter()
        .map(|row| {
            let frame = read_next_frame(&mut reader, MAX_FRAME).unwrap();
            (row.count, row.types, frame)
        })
        .collect()
}

#[test]
fn removal_candidates_with_citizens_or_households_are_rejected() {
    for kinds in [4 | 8, 4 | HOUSEHOLD_KIND] {
        let row = Archetype {
            start: 0,
            count: 1,
            kinds,
            types: Vec::new(),
        };
        // 空のフレーム。
        assert!(plan_rows(&mut Cursor::new([0; 8]), &[], &[row]).is_err());
    }
}

#[test]
fn reference_with_different_original_bytes_is_rejected() {
    let remap = EntityRemap::from_archetypes([(2, false)]).unwrap();
    let codec = StrideCodec::identity();
    let frame = ids(&[1]);
    let rewrite = |recorded| trace(&[(&frame, 0, recorded)]).rewrite(&frame, &remap, &codec, 0);
    assert_eq!(rewrite(1), Ok(frame.clone()));
    assert!(rewrite(0).is_err());
}

/// 市民の行は、分割しても各部にペイロードが残るように乱数の種（1件2バイト）も持たせる。
const SEED: &str = "Game.Common.PseudoRandomSeed";

#[test]
fn removed_people_compact_ids_and_split_only_broken_links() {
    // 保存ID 0 が人物、1・2 が市民。人物を消すと市民は 0・1 に詰まる。
    // 市民の 1 件目だけが、消える人物を同行者の代表にしている。
    let types = [(1, HUMAN), (1, CITIZEN), (2, GROUP_MEMBER), (2, SEED)];
    let members = sized(&ids(&[0, 2]));
    let frame = [members.clone(), sized(&[1, 2, 3, 4])].concat();
    let data = save_data(
        &types,
        &[(1, vec![0], Vec::new()), (2, vec![1, 2, 3], frame.clone())],
    );
    let mut trace = trace(&[(&frame, 4, 0), (&frame, 8, 2)]);
    let output = rewrite_save_data(&data, &mut trace, &StrideCodec::identity(), None).unwrap();
    assert_eq!(
        read_rows(&output),
        [
            (1, vec![1, 3], sized(&[1, 2])),
            (
                1,
                vec![1, 2, 3],
                [sized(&ids(&[1])), sized(&[3, 4])].concat()
            ),
        ]
    );
}

#[test]
fn broken_transports_are_dropped_only_for_whole_rows() {
    let types = [(1, HUMAN), (1, CITIZEN), (2, TRANSPORT), (2, SEED)];
    let run = |transports: [i32; 2]| {
        let frame = [sized(&ids(&transports)), sized(&[1, 2, 3, 4])].concat();
        let data = save_data(
            &types,
            &[(1, vec![0], Vec::new()), (2, vec![1, 2, 3], frame.clone())],
        );
        let mut trace = trace(&[(&frame, 4, transports[0]), (&frame, 8, transports[1])]);
        rewrite_save_data(&data, &mut trace, &StrideCodec::identity(), None)
    };
    // 行の全員の参照が切れたら、その型を行から外す。
    assert_eq!(
        read_rows(&run([0, 0]).unwrap()),
        [(2, vec![1, 3], sized(&[1, 2, 3, 4]))]
    );
    // 一部だけ切れる行は分割が必要になるが、CurrentTransport の分割は未対応なので中止する。
    let error = run([0, 2]).unwrap_err();
    assert!(error.contains("分割に未対応"), "{error}");
}

#[test]
fn splitting_unsupported_types_is_rejected() {
    let ty = Component {
        name: "Game.Unknown".into(),
        flag: 2,
        kind: 0,
        reference: None,
        optional_link: false,
    };
    let codec = StrideCodec::identity();
    assert!(slice_component(&ty, &[0; 8], 2, 0..1, &codec).is_err());
}
