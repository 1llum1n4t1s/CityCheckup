//! 満車・経路失敗・遠い車庫からの戻りを確かめる試験コピーの作成と照合を行うCLI。
//! ゲーム付属の PipelinePlugin.dll を、圧縮済みの車庫形状の展開に使う。
use cok_inspector::save_data::{
    citizen_categories, compare_creatures, count_entities, inspect_people_trial,
    inspect_vehicle_trial, job_market, moving_away_report, path_demand, probe_components,
    rekey_manifest, save_sizes, write_people_trial, write_vehicle_trial,
};
use std::ffi::OsString;
use std::fs::OpenOptions;
use std::io::Write;
use std::path::Path;

fn run(args: &[OsString]) -> Result<(), String> {
    let text = |v: &OsString| v.to_string_lossy().into_owned();
    if let [mode, input] = args
        && mode == "--jobs"
    {
        print!("{}", job_market(Path::new(input))?);
        return Ok(());
    }
    if let [mode, input] = args
        && mode == "--path-demand"
    {
        print!("{}", path_demand(Path::new(input))?);
        return Ok(());
    }
    if let [mode, input] = args
        && mode == "--citizens"
    {
        print!("{}", citizen_categories(Path::new(input))?);
        return Ok(());
    }
    if let [mode, input] = args
        && mode == "--moving-away"
    {
        print!("{}", moving_away_report(Path::new(input))?);
        return Ok(());
    }
    if let [mode, input, specs @ ..] = args
        && mode == "--count"
    {
        let specs: Vec<String> = specs.iter().map(text).collect();
        let specs: Vec<&str> = specs.iter().map(String::as_str).collect();
        print!("{}", count_entities(Path::new(input), &specs)?);
        return Ok(());
    }
    if let [mode, input, anchor, names @ ..] = args
        && mode == "--probe"
    {
        let names: Vec<String> = names.iter().map(text).collect();
        let names: Vec<&str> = names.iter().map(String::as_str).collect();
        print!(
            "{}",
            probe_components(Path::new(input), &text(anchor), &names)?
        );
        return Ok(());
    }
    if let [
        mode,
        input,
        output,
        plugin,
        manifest,
        package,
        data,
        metadata,
        texture,
    ] = args
        && mode == "--write"
    {
        return record_trial(Path::new(manifest), Path::new(output), || {
            write_vehicle_trial(
                Path::new(input),
                Path::new(output),
                Path::new(plugin),
                [package, data, metadata, texture].map(|id| id.to_str().unwrap_or("")),
            )
        });
    }
    if let [mode, input, plugin, manifest] = args
        && mode == "--check"
    {
        let manifest = std::fs::read_to_string(manifest).map_err(|e| e.to_string())?;
        print!(
            "{}",
            inspect_vehicle_trial(Path::new(input), Path::new(plugin), &manifest)?
        );
        return Ok(());
    }
    if let [
        mode,
        input,
        output,
        plugin,
        manifest,
        package,
        data,
        metadata,
        texture,
    ] = args
        && mode == "--write-people"
    {
        return record_trial(Path::new(manifest), Path::new(output), || {
            write_people_trial(
                Path::new(input),
                Path::new(output),
                Path::new(plugin),
                [package, data, metadata, texture].map(|id| id.to_str().unwrap_or("")),
            )
        });
    }
    if let [mode, input, plugin, manifest] = args
        && mode == "--check-people"
    {
        let manifest = std::fs::read_to_string(manifest).map_err(|e| e.to_string())?;
        print!(
            "{}",
            inspect_people_trial(Path::new(input), Path::new(plugin), &manifest)?
        );
        return Ok(());
    }
    if let [mode, input] = args
        && mode == "--sizes"
    {
        print!("{}", save_sizes(Path::new(input))?);
        return Ok(());
    }
    if let [mode, trial, plugin, manifest] = args
        && mode == "--rekey"
    {
        let manifest = std::fs::read_to_string(manifest).map_err(|e| e.to_string())?;
        print!(
            "{}",
            rekey_manifest(Path::new(trial), Path::new(plugin), &manifest)?
        );
        return Ok(());
    }
    if let [mode, before, after, plugin] = args
        && mode == "--creatures"
    {
        print!(
            "{}",
            compare_creatures(Path::new(before), Path::new(after), Path::new(plugin))?
        );
        return Ok(());
    }
    Err(concat!(
        "vehicle-trial --probe <入力> <基準の型> [<型>...]\n",
        "vehicle-trial --write <入力> <出力cok> <PipelinePlugin.dll> <試験記録> <CID 4つ>\n",
        "vehicle-trial --check <入力> <PipelinePlugin.dll> <試験記録>\n",
        "vehicle-trial --write-people <入力> <出力cok> <PipelinePlugin.dll> <試験記録> <CID 4つ>\n",
        "vehicle-trial --check-people <入力> <PipelinePlugin.dll> <試験記録>\n",
        "vehicle-trial --rekey <試験コピー> <PipelinePlugin.dll> <試験記録>\n",
        "vehicle-trial --creatures <元セーブ> <自動保存> <PipelinePlugin.dll>\n",
        "vehicle-trial --count <入力> [<型>[+<型>|-<型>...]...]\n",
        "vehicle-trial --jobs <入力>\n",
        "vehicle-trial --path-demand <入力>\n",
        "vehicle-trial --citizens <入力>\n",
        "vehicle-trial --moving-away <入力>\n",
        "vehicle-trial --sizes <入力>",
    )
    .into())
}

/// 試験コピーを書き出し、照合に使う試験記録を画面と新しいファイルへ残す。
/// 記録で出力セーブや既存のファイルを上書きしないようにする。
fn record_trial(
    manifest: &Path,
    output: &Path,
    write: impl FnOnce() -> Result<String, String>,
) -> Result<(), String> {
    // Windows はパスの大文字小文字を区別しないので、絶対パスを小文字にそろえて比べる。
    let normalize = |path: &Path| {
        std::path::absolute(path)
            .map(|path| path.to_string_lossy().to_lowercase())
            .map_err(|e| e.to_string())
    };
    let (record, save) = (normalize(manifest)?, normalize(output)?);
    if record == save || record == format!("{save}.cid") {
        return Err("試験記録の出力先が出力セーブと同じです".into());
    }
    if manifest.exists() {
        return Err("試験記録の出力先がすでに存在します".into());
    }
    let text = write()?;
    // 記録の保存に失敗しても内容が残るよう、先に画面へ出す。
    print!("{text}");
    OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(manifest)
        .and_then(|mut file| file.write_all(text.as_bytes()))
        .map_err(|e| format!("試験記録を保存できませんでした: {e}"))
}

fn main() {
    if let Err(error) = run(&std::env::args_os().skip(1).collect::<Vec<_>>()) {
        eprintln!("{error}");
        std::process::exit(1);
    }
}
