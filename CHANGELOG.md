# Changelog

City Checkup（Cities: Skylines II 用 mod）の変更履歴です。各版の節は Paradox Mods の変更履歴（ChangeLog）にもそのまま使われるため、
英語と日本語の両方で書きます（`mod/scripts/Release-ParadoxMods.ps1` が `## [版]` の節を取り出して送ります）。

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
