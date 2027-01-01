use std::io::{self, Read};
use zip::ZipArchive;

/// ZIP の中で、名前が `suffix` で終わる最初の項目の名前を返す。
///
/// zip 9 からは `file_names()` が名前ごとに `Result` を返す（名前の符号化が不正な項目があり得るため）。
/// 読めない名前の項目は探している項目ではないので飛ばし、従来どおり最初に一致した名前を使う。
pub fn find_entry_name<R: Read + io::Seek>(zip: &ZipArchive<R>, suffix: &str) -> Option<String> {
    zip.file_names()
        .filter_map(Result::ok)
        .find(|name| name.ends_with(suffix))
        .map(|name| name.into_owned())
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::fs::File;

    #[test]
    fn real_saves_show_entity_counts_and_references() {
        for (var, counts, humans) in [
            (
                "COK_TEST_SAMPLE",
                [17601, 15154, 17839, 73445],
                [Some(0), Some(17837), None],
            ),
            (
                "COK_TEST_MICHATOWN",
                [107856, 95402, 57651, 673817],
                [Some(0), Some(57645), Some(1)],
            ),
        ] {
            let Some(path) = std::env::var_os(var) else {
                continue;
            };
            let mut zip = ZipArchive::new(File::open(&path).unwrap()).unwrap();
            let name = find_entry_name(&zip, ".SaveGameData").unwrap();
            let entry = zip.by_name(&name).unwrap();
            let report = crate::save_data::analyze(entry).unwrap();
            assert_eq!(report.counts, counts, "{var}");
            for (actual, expected) in report.human_references().into_iter().zip(humans) {
                if let Some(expected) = expected {
                    assert_eq!(actual, expected, "{var}");
                }
            }
        }
    }
}
