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
            ("s.SaveGameMetadata.cid", "metadata"),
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
