use super::clean::{plan_rows, preview_cleanup};
use super::*;
use crate::capture::{CaptureReader, CapturedReference, FrameKey};
use crate::remap::EntityRemap;
use std::collections::HashSet;
use std::fs::File;
use zip::ZipArchive;

#[test]
fn capture_covers_every_known_beartris_vehicle_reference() {
    let (Some(path), Some(trace)) = (
        std::env::var_os("COK_TEST_SAMPLE"),
        std::env::var_os("COK_TEST_REFERENCE_CAPTURE"),
    ) else {
        return;
    };
    let mut zip = ZipArchive::new(File::open(path).unwrap()).unwrap();
    let name = crate::archive::find_entry_name(&zip, ".SaveGameData").unwrap();
    let mut reader = BufReader::new(zip.by_name(&name).unwrap());
    let header = find_first_frame(&mut reader).unwrap();
    let types = parse_types(&read_frame(&mut reader, header, MAX_TABLE).unwrap()).unwrap();
    validate_systems(&read_next_frame(&mut reader, MAX_TABLE).unwrap()).unwrap();
    let rows = parse_archetypes(&read_next_frame(&mut reader, MAX_TABLE).unwrap(), &types).unwrap();
    let mut missing = HashSet::new();
    for row in &rows {
        if !row.types.iter().any(|&id| types[id].reference == Some(0)) {
            skip_frame(&mut reader).unwrap();
            continue;
        }
        let frame = read_next_frame(&mut reader, MAX_FRAME).unwrap();
        let key = FrameKey::for_payload(&frame).unwrap();
        let mut rest = frame.as_slice();
        for &id in &row.types {
            if types[id].flag == 1 {
                continue;
            }
            let offset = frame.len() - rest.len() + 4;
            let block = sized_bytes(&mut rest).unwrap();
            if types[id].reference == Some(0) {
                for (index, vehicle) in block.as_chunks::<8>().0.iter().enumerate() {
                    let id = i32::from_le_bytes(vehicle[..4].try_into().unwrap());
                    let item = CapturedReference {
                        frame: key,
                        offset: (offset + index * 8) as u32,
                        id,
                    };
                    assert!(missing.insert(item));
                }
            }
        }
    }
    assert_eq!(missing.len(), 7104);
    let mut captured = CaptureReader::new(BufReader::new(File::open(trace).unwrap())).unwrap();
    let mut count = 0;
    while let Some(reference) = captured.next_reference().unwrap() {
        count += 1;
        missing.remove(&reference);
    }
    println!(
        "captured {count} references; vehicle matches {}/7104",
        7104 - missing.len()
    );
    assert!(
        missing.is_empty(),
        "未捕捉の CurrentVehicle: {}",
        missing.len()
    );
}

#[test]
fn cleanup_preview_selects_the_known_beartris_removals() {
    let Some(path) = std::env::var_os("COK_TEST_SAMPLE") else {
        return;
    };
    let plan = preview_cleanup(Path::new(&path)).unwrap();
    assert_eq!(
        (
            plan.pedestrians,
            plan.citizens,
            plan.households,
            plan.parked
        ),
        (17_839, 73_445, 40_807, 15_154)
    );
    assert_eq!(
        plan.vehicle_ids,
        [494_765, 795_274, 870_195, 870_196, 870_197, 870_198]
    );
}

#[test]
fn planned_removals_rewrite_real_beartris_chirps() {
    let Some(path) = std::env::var_os("COK_TEST_SAMPLE") else {
        return;
    };
    let data = read_save_data(Path::new(&path)).unwrap();
    let mut reader = BufReader::new(std::io::Cursor::new(&data));
    let header = find_first_frame(&mut reader).unwrap();
    let types = parse_types(&read_frame(&mut reader, header, MAX_TABLE).unwrap()).unwrap();
    let systems = read_next_frame(&mut reader, MAX_TABLE).unwrap();
    let system_names = validate_systems(&systems).unwrap();
    let rows = parse_archetypes(&read_next_frame(&mut reader, MAX_TABLE).unwrap(), &types).unwrap();
    let (_, removed) = plan_rows(&mut reader, &types, &rows).unwrap();
    let chirps = system_names
        .iter()
        .position(|name| *name == "Game.UI.InGame.ChirpLinkSystem")
        .unwrap();
    for _ in 0..chirps {
        skip_frame(&mut reader).unwrap();
    }
    let frame = read_next_frame(&mut reader, MAX_FRAME).unwrap();

    let counts = || rows.iter().map(|row| row.count);
    let remap = EntityRemap::from_archetypes(counts().zip(removed)).unwrap();
    let edited = remap.rewrite_chirps(&frame).unwrap();
    assert_eq!(edited.len(), frame.len());
    assert_ne!(edited, frame);

    let unchanged = EntityRemap::from_archetypes(counts().map(|count| (count, false))).unwrap();
    assert_eq!(unchanged.rewrite_chirps(&frame).unwrap(), frame);
}
