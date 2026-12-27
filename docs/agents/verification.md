# 動作確認の手順

[AGENTS.md](../../AGENTS.md) から分けた、実セーブとゲーム内での確認手順。

- `cargo test` の実セーブを使うテストは、環境変数で渡したセーブがあるときだけ中身を確かめる。変数が無いと何もせずに成功するので、通っただけでは実セーブで確かめたことにならない。実セーブで確かめるときは、設定してから実行する。
  - `COK_TEST_SAMPLE`: 確認用の `.cok` セーブ（Beartris の街）のパス。
  - `COK_TEST_MICHATOWN`: 大きい街の `.cok` セーブ（Michatown）のパス。
  - 期待値はこの 2 本のセーブの件数に固定しているので、別のセーブを渡すと失敗する。
  - `COK_TEST_REFERENCE_CAPTURE`: `tools/reference-capture` で記録した参照の記録（トレース）のパス。`COK_TEST_SAMPLE` と両方そろったときだけ照合する。
- ゲーム内の確認は、`Mods\CityCheckup\` に置く目印ファイル（`debug-report`、`debug-missing`、`debug-delete`、`debug-speed3`、DLC の診断 `debug-dlc`、DLC の取り除き `debug-dlc-remove`、MOD 使用の記録を消す `debug-clear-mods`、英語表示に固定する `debug-lang-en`。`mod/src/CityCheckup/DebugMarkers.cs`）で UI 操作を代替し、`Player.log` と画面保存で結果を見る。通常の利用者環境には置かない。目印は、パネルを自動で開く判定（`debug-report`、`debug-missing`、`debug-delete`、`debug-dlc-remove`）がゲームの起動時、それ以外の動作が街の読み込み完了時に読まれるので、置く・消すはゲームを起動する前に行う（`debug-speed3` だけは `debug-report` の動作中に毎秒調べる）。
- 実セーブでの削除確認は、自動保存で上書きされる前にゲームを止め、保存一覧の前後を比較する。
- 確認用に `Mods\CityCheckup\` へ開発版を直接置くと、購読している公開版と二重に読み込まれる。確認の間は購読を無効にし、終わったら直接置きを片付けて購読へ戻す。
