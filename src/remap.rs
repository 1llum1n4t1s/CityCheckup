use std::ops::Range;

#[cfg(test)]
mod layouts;
#[cfg(test)]
pub use layouts::{ReferenceBufferElement, ReferenceLayout};

const NULL_ENTITY: i32 = -1;

/// アーキタイプ順の旧IDを、削除後の連続したIDに対応付ける。
pub struct EntityRemap {
    runs: Vec<Run>,
    remaining: i32,
}

struct Run {
    old: Range<i32>,
    new_start: Option<i32>,
}

impl EntityRemap {
    /// 各入力は元のアーキタイプの件数と、そのアーキタイプを削除するかどうか。
    pub fn from_archetypes(
        archetypes: impl IntoIterator<Item = (u32, bool)>,
    ) -> Result<Self, String> {
        let mut runs = Vec::new();
        let mut start = 0i32;
        let mut remaining = 0i32;
        for (count, removed) in archetypes {
            if count == 0 {
                continue;
            }
            let count = i32::try_from(count).map_err(|_| "保存IDの範囲を超えています")?;
            let end = start
                .checked_add(count)
                .ok_or("保存IDの範囲を超えています")?;
            runs.push(Run {
                old: start..end,
                new_start: (!removed).then_some(remaining),
            });
            if !removed {
                remaining += count;
            }
            start = end;
        }
        Ok(Self { runs, remaining })
    }

    pub fn remaining(&self) -> i32 {
        self.remaining
    }

    pub fn resolve(&self, old_id: i32) -> Result<i32, String> {
        if old_id == NULL_ENTITY {
            return Ok(NULL_ENTITY);
        }
        let index = self.runs.partition_point(|run| run.old.end <= old_id);
        let run = self
            .runs
            .get(index)
            .filter(|run| run.old.contains(&old_id))
            .ok_or_else(|| format!("参照先の保存IDが範囲外です ({old_id})"))?;
        Ok(run
            .new_start
            .map_or(NULL_ENTITY, |start| start + (old_id - run.old.start)))
    }

    fn rewrite_id(&self, field: &mut [u8], dictionary_key: bool) -> Result<(), String> {
        let old = i32::from_le_bytes(field.try_into().unwrap());
        let new = self.resolve(old)?;
        // ChirpLinkSystem は空のキーを読み飛ばさない。該当時は項目そのものの削除が必要。
        if dictionary_key && old != NULL_ENTITY && new == NULL_ENTITY {
            return Err("削除対象がチャープ辞書のキーになっています".into());
        }
        field.copy_from_slice(&new.to_le_bytes());
        Ok(())
    }

    /// チャープ辞書の参照を書き換える。可変長で末尾に並ぶため、記録の欠けの確認にも使う。
    pub fn rewrite_chirps(&self, payload: &[u8]) -> Result<Vec<u8>, String> {
        check_system_length(payload)?;
        let mut output = payload.to_vec();
        let mut rest = &mut output[4..];
        let count = read_count(take(&mut rest, 4)?)?;
        for _ in 0..count {
            self.rewrite_id(take(&mut rest, 4)?, true)?;
            self.rewrite_cached_name(&mut rest)?;
            let links = read_count(take(&mut rest, 4)?)?;
            for _ in 0..links {
                self.rewrite_cached_name(&mut rest)?;
            }
        }
        if !rest.is_empty() {
            return Err("チャープの末尾に未解釈のデータがあります".into());
        }
        Ok(output)
    }

    fn rewrite_cached_name(&self, rest: &mut &mut [u8]) -> Result<(), String> {
        self.rewrite_id(take(rest, 4)?, false)?;
        take(rest, 4)?; // NameType
        skip_string(rest)?; // NameID
        let args = read_count(take(rest, 4)?)?;
        for _ in 0..args {
            skip_string(rest)?;
        }
        Ok(())
    }
}

fn take<'a>(rest: &mut &'a mut [u8], size: usize) -> Result<&'a mut [u8], String> {
    if size > rest.len() {
        return Err("参照ブロックが途中で終わっています".into());
    }
    let (head, tail) = std::mem::take(rest).split_at_mut(size);
    *rest = tail;
    Ok(head)
}

fn skip_string(rest: &mut &mut [u8]) -> Result<(), String> {
    // ゲームはバイト長ではなく、BinaryReader.Read(char) の呼び出し回数を書く。
    let chars = read_count(take(rest, 4)?)?;
    for _ in 0..chars {
        let lead = take(rest, 1)?[0];
        let continuations = match lead {
            0..=0x7f => 0,
            0xc0..=0xdf => 1,
            0xe0..=0xef => 2,
            0xf0..=0xf7 => 3,
            _ => return Err("文字列の先頭バイトが不正です".into()),
        };
        if take(rest, continuations)?
            .iter()
            .any(|byte| byte & 0xc0 != 0x80)
        {
            return Err("文字列の継続バイトが不正です".into());
        }
    }
    Ok(())
}

fn check_system_length(payload: &[u8]) -> Result<(), String> {
    let stored = read_count(payload)?;
    if Some(stored) != payload.len().checked_sub(4) {
        return Err("システムブロックの長さが一致しません".into());
    }
    Ok(())
}

fn read_count(data: &[u8]) -> Result<usize, String> {
    let bytes = data.get(..4).ok_or("レコードの長さ欄がありません")?;
    usize::try_from(i32::from_le_bytes(bytes.try_into().unwrap()))
        .map_err(|_| "負のレコード長または件数です".into())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn remaps_only_entity_fields_in_component_and_system_blocks() {
        let remap =
            EntityRemap::from_archetypes([(2, false), (2, true), (0, true), (2, false)]).unwrap();
        assert_eq!(remap.remaining(), 4);
        assert_eq!(remap.resolve(1), Ok(1));
        assert_eq!(remap.resolve(2), Ok(-1));
        assert_eq!(remap.resolve(4), Ok(2));
        assert_eq!(remap.resolve(-1), Ok(-1));
        assert!(remap.resolve(6).is_err());
        let bytes = |values: &[i32]| {
            values
                .iter()
                .flat_map(|value| value.to_le_bytes())
                .collect::<Vec<_>>()
        };
        let source = bytes(&[3, 3, 5, 5]);
        assert_eq!(
            remap
                .rewrite(&source, ReferenceLayout::CurrentVehicle { entities: 2 })
                .unwrap(),
            bytes(&[-1, 3, 3, 5])
        );
        assert_eq!(
            remap
                .rewrite(&bytes(&[20, 2, 2, 2, 5, 5]), ReferenceLayout::TriggerSystem)
                .unwrap(),
            bytes(&[20, 2, -1, 2, 3, 5])
        );
        assert!(
            remap
                .rewrite(&source, ReferenceLayout::CurrentVehicle { entities: 1 })
                .is_err()
        );
        assert!(
            remap
                .rewrite(&bytes(&[4, 6]), ReferenceLayout::CitySystem)
                .is_err()
        );
        // 旧統計システムでは固定の3参照と配列だけがID。後続の統計値は同じ数値でも維持する。
        assert_eq!(
            remap
                .rewrite(
                    &bytes(&[44, 1, 2, 5, 1, 2, 5, 2, 3, 4, 4, 5]),
                    ReferenceLayout::LegacyCityStatisticsEntities,
                )
                .unwrap(),
            bytes(&[44, 1, -1, 3, 1, 2, 5, 2, -1, 2, 4, 5])
        );
    }
}
