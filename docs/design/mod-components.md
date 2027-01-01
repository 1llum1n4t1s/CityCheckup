# mod の部品と責務

[DESIGN.md](../../DESIGN.md) から分けた、`mod/` の部品ごとの責務。

| 部品 | 責務 |
| --- | --- |
| `Mod`（`IMod`） | システムと設定の登録だけを行う。ゲームの処理は変えない。設定の登録に失敗しても診断は使える。 |
| `CheckupSettings` | ゲームの設定画面に出す開閉キー（既定は Ctrl+Shift+C）と、その日英の文言。 |
| `CityCheckup.Core` | ゲーム型に依存しない判定・集計・JSON 生成。`LoadReport`（総合判定・所見と JSON）、`JobMarket`（学歴別の求職者と空き職場、地区ごとの失業）、`CityNeeds`（通勤・学校・住宅・火葬場の集計）・`CityAdvice`（街づくりの助言の判定と文）、`PathfindSources`（システム名から依頼元の分類と区間の差分）、`SpeedSampler`（速度が設定より遅い理由を、経路探し待ちと 1 フレームの処理時間に分けて集計）、`MissingAssets`（欠落アセットの集約）、`DlcDiagnostics`（DLC を要求する参照の集計と次の保存での予測）・`DlcRemoval`（処置の表、ブランドの付け替え先の選択、路線の車両指定の書き換え）・`DlcView`（DLC タブの表示単位と JSON）、`UsedModsView`（MOD 使用の記録の JSON）、`UiLanguage`（ゲームのロケールから日本語／英語を決める）、`JsonText`。 |
| `Analysis/CityScanner` | 市民・世帯・職場をたどって `JobMarket` と世帯の集計を作る（読み取り専用）。市民・世帯は `Disabled` の物も数える（Big City Performance などが人数を減らすために一時的に止めた住人を数から外さないため）。 |
| `Analysis/NeedsScanner` | 働く人の通勤時間、学校の対象者と席、空いている住宅、火葬場の処理能力と霊柩車を数えて `CityNeeds` を作る（読み取り専用）。市民は最大約 2 万人を等間隔に抜き出す。 |
| `Analysis/LoadProbeSystem` | 画面のフレームごとに、ゲーム自身の公開値（`SimulationSystem` の速度・1 フレームの処理時間、`PathfindResultSystem` の結果待ちと `queryStats`）を読む。区間の始めと終わりの `queryStats` の差から、依頼元システムごとの件数・成功数・探索の作業量を出す。 |
| `Ui/PanelUISystem` | 負荷分析パネルのバインディング（グループ `cityCheckup`）。開いている間だけ集計を動かし、結果を JSON 文字列 1 本で UI へ渡す。表示言語（`locale` バインディング）も毎秒ゲームの言語設定から読んで渡す。 |
| `Ui/CameraJump` | 「見に行く」でカメラを移す。 |
| `Missing/MissingAssetSystem` | 欠落プレハブを参照する物を探し、選ばれたものを削除する。 |
| `Common/GameNames` | prefab の内部名からゲーム内の表示名を引く。引けなければ null を返し、UI は内部名を出す。 |
| `Common/EntityRules` | 物の種類・単独で消してよいか・位置の判定（欠落アセットと DLC で共有）。 |
| `Common/RemovalCascade` | 直接消す物から、一緒に消える付属建物・拡張・エリア・付属物をたどる（欠落アセットの削除、DLC の取り除きと予測で共有）。 |
| `Dlc/DlcScanner` | 保存時の `PrimaryPrefabReferencesSystem` と同じ条件で参照を照会し（システムが持つ参照のうち公開されているものを含む）、保有 Entity の種類・参照先の欠落・処置で分類して `DlcDiagnostics` に数えさせる（読み取り専用）。付属物の組み直しを頼む相手（最上位の持ち主）の判定も持ち、取り除きと共有する。 |
| `Dlc/DlcRemovalSystem` | DLC タブのバインディング（`dlc`・`scanDlc`・`jumpDlc`・`removeDlc`）。選ばれたコンテンツの参照を取り除く。同じタブの「MOD 使用の記録」（`usedMods`・`clearUsedMods`）も持ち、ゲームの `CityConfigurationSystem.usedMods`（保存の「mod を使用」の印）をボタンで消す。目印 `debug-clear-mods` があるときは、読み込み完了の後に記録をログに書いて消す。 |
| `Dlc/DlcDiagnosticSystem` | 目印 `debug-dlc` があるときだけ、診断をログに書く（読み取り専用）。 |
| `mod/ui` | タブ付きパネル（負荷分析／欠落アセット／DLC・MOD 記録）。ボタン・開閉する節・スクロールする枠は `ui.tsx` にまとめる。文言は `i18n.ts` に日英を持つ。Bun で `CityCheckup.mjs` にビルドし、`GameTopLeft` に登録する。 |
