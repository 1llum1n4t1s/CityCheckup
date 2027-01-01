# Changelog

City Checkup（Cities: Skylines II 用 mod）の変更履歴です。各版の節は Paradox Mods の変更履歴（ChangeLog）にもそのまま使われるため、
英語と日本語の両方で書きます（`mod/scripts/Release-ParadoxMods.ps1` が `## [版]` の節を取り出して送ります）。

## [Unreleased]

## [1.0.3] - 2027-01-01

- Updated for game version 1.7.0.
- Load analysis now gives city planning advice to reduce load (school places, long commutes, jobs that need less education, housing, and surplus crematoriums or schools), with a "Show" button where a location applies.
- Fixed: deleting missing assets or removing DLC content could leave behind areas or roads of a building's attached buildings and upgrades with no owner.
- Fixed: the DLC tab did not account for things that disappear together with what you remove, so its list and "remains after removal" forecast could be wrong.
- Fixed: a failure while cleaning up after DLC removal was not reported in the result.
- The job search finding no longer says that everyone searching again is unable to get a job.
- ゲームの 1.7.0 に対応しました。
- 負荷分析：負荷を減らすための街づくりの助言（学校の席、長い通勤、学歴が低くても就ける職場、住宅、多すぎる火葬場・学校）を表示するようにしました。場所がある助言は「見に行く」で確認できます。
- 修正：欠落アセットの削除や DLC の取り除きで、建物の付属建物や拡張が持つエリア・道路が、持ち主のないまま残ることがありました。
- 修正：DLC タブが、取り除く物と一緒に消える物を考慮せず、一覧や「取り除いても残る」の予測がずれることがありました。
- 修正：DLC の取り除きの後始末に失敗しても、結果に表示されませんでした。
- 職探しの所見で、探し直している人がみな職に就けないかのような言い方をやめました。

## [1.0.2] - 2026-12-27

- Load analysis now starts with an overall verdict and the main cause, and also detects slowdowns caused by a low frame rate. Detailed numbers are folded away until you open them.
- Open or close the panel with Ctrl+Shift+C (you can change the key in the game's options). While something is selected, the panel folds and "Back to City Checkup" returns you to where you were.
- Missing assets and DLC: a confirmation shows what will happen before anything is deleted or removed, and the result explains what could not be removed and why. You can also select all deletable objects at once.
- Clearing the "this save uses mods" record now asks for confirmation first.
- Fixed: open jobs counted outside connections and destroyed buildings, so the number of jobs and the distance to them could be wrong.
- Fixed: the panel could stay stuck on "searching" if a search failed.
- Clearer wording throughout, using the game's own education level names.
- 負荷分析：先頭に総合判定と主な原因を表示し、画面のフレームレート不足による遅れも見つけるようにしました。細かい数値は「開く」を押すと表示します。
- Ctrl+Shift+C でパネルを開閉できます（キーはゲームの設定画面で変えられます）。物を選択している間はパネルを畳み、「街の診断に戻る」で元の位置から続けられます。
- 欠落アセット・DLC：削除や取り除きの前に、何が起きるかを確認できるようにし、取り除けなかった物とその理由も表示します。消せる物をまとめて選べます。
- 「MOD を使用しています」の記録を消す前に、確認を出すようにしました。
- 修正：空き職場に市外への接続と倒壊した建物を数えていたため、件数や職場までの距離がずれることがありました。
- 修正：探すのに失敗すると、「探しています」のまま止まることがありました。
- 全体の文言を分かりやすくし、学歴の呼び方をゲームに合わせました。

## [1.0.1] - 2026-11-18

- New DLC tab: shows which DLC your next save will require and why, and after you disable a DLC, removes the references (vehicles, props, brands, companies, line vehicle settings) so the save no longer requires it.
- The DLC tab can also clear the "this save uses mods" record.
- Load analysis now also counts citizens that other mods (such as Big City Performance) put to sleep, so unemployment is no longer underestimated.
- Missing assets: assets whose name cannot be read are now shown in the panel language.
- 新しい「DLC」タブ：次の保存でセーブが必要とする DLC とその原因を表示し、DLC を無効にした後に参照（車両、付属物、ブランド、会社、路線の車両指定）を取り除いて、セーブが DLC を必要としないようにできます。
- DLC タブで、セーブに付く「MOD を使用しています」の記録も消せます。
- 負荷分析：ほかの mod（Big City Performance など）が一時的に止めた市民も数えるようにし、失業者が少なく出ないようにしました。
- 欠落アセット：名前を読めないアセットを、パネルの言語で表示するようにしました。

## [1.0.0] - 2026-11-12

- First stable version. No functional changes from 0.1.0.
- 正式版。0.1.0 からの機能の変更はありません。

## [0.1.0] - 2026-11-12

- First release on Paradox Mods (ID 167225).
- Load analysis: splits the slowdown into waiting for pathfinding and simulation frame time, shows pathfinding work and success rate per request type, and lists districts short of jobs.
- Missing assets: finds objects left by uninstalled mods, jumps to them and deletes the selected ones.
- The panel follows the game language (Japanese or English).
- 初回公開。負荷分析（遅れの原因の切り分け・経路探しの作業量・職の足りない地区）と、欠落アセットの検出・削除。ゲームの言語に合わせて日本語／英語で表示。
