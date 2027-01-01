#![cfg_attr(not(test), windows_subsystem = "windows")]

mod windows;

fn main() {
    // ファイル選択のダイアログは作業フォルダーを変えるので、先に完全パスにする。
    let initial = std::env::args_os()
        .nth(1)
        .map(std::path::PathBuf::from)
        .map(|path| std::path::absolute(&path).unwrap_or(path));
    windows::run(initial);
}
