# DESIGN.md

City Checkup の設計。作業規約とコマンドは [AGENTS.md](AGENTS.md)、利用手順は [README.md](README.md)。

## 目的

Cities: Skylines II の街が重い原因を見える化し、アンインストールした mod の置き土産と、外した DLC を要求し続ける原因を安全に片付ける。
製品の主軸はゲーム内のコード mod（`mod/`）。`.cok` セーブをオフラインで調べて整理する Rust ツール（`src/`）は、mod 以前の成果として残している補助ツール。

## mod（`mod/`）

ゲームのシステムと UI（`mod/src/CityCheckup`、`mod/ui`）と、ゲーム型に依存しない判定・集計（`CityCheckup.Core`）に分かれる。部品ごとの責務は [docs/design/mod-components.md](docs/design/mod-components.md)。

### データフロー

1. 負荷分析: パネルを開く → `PanelUISystem` が `LoadProbeSystem` の収集を有効にし、実時間 1 秒ごとに速度を更新、10 秒ごとに `CityScanner` の走査を、一時停止していない時間で 10 秒測るごとに `LoadProbeSystem` の区間の締め（経路探しの作業量・速度の内訳）を実行 → Core の `LoadReport` が総合判定（一時停止中・計測中・遅い・注意・良好）と所見の JSON にする（`NeedsScanner` が 1 分ごとに数える通勤・学校・住宅・火葬場からは、`CityAdvice` が街づくりの助言を作って同じ JSON に入れる） → UI が `JSON.parse` して表示。
2. 欠落アセット: 「探す」→ 数フレーム待ってから（「探しています」を先に描かせるため。DLC も同じ）、PrefabData が無効化されたプレハブ（読み込み時に見つからなかったもの）を集め、`PrefabRef` で参照する物を数える → 元の名前は `PrefabSystem` の旧 ID から引く → UI が名前ごとに一覧表示 → 選択し、確認してから削除すると `EndFrameBarrier` で `Deleted` を付ける。
3. DLC: 「探す」→ 保存時と同じ照会で DLC への参照を数えて一覧にする → 2 段階の確認の後、その時点で照会し直して取り除き、探し直す。処置の順と理由は [docs/design/dlc-removal.md](docs/design/dlc-removal.md)。

### 不変条件

- 分析・表示は読み取り専用。ゲームの状態を変えるのは、プレイヤーが UI で選んだときの削除・付け替え（欠落アセットの削除と、DLC の参照の取り除き）だけ。
- DLC で取り除くのは、参照先の prefab が欠落している（DLC を外して読み込んだ）ものだけ。DLC が有効なままだと、ゲームが車両の選び直し・付属物の組み直し・企業の初期化で同じ prefab を選び直すので、一覧で「無効にして読み込み直す」と案内するだけにする。
- 削除・付け替えは `EndFrameBarrier` のコマンドバッファで行う（ゲームの情報パネルの「削除」と同じ）。UIUpdate の段で `EntityManager` から直接 `Deleted` を付けると、同じフレームの後片付けで消えて参照が宙に浮く。例外は路線の車両指定で、ゲームの UI と同じくメインスレッドで直接書き換える。
- 重い処理（全市民の走査、全物体の探索）は、パネルの該当タブを開いている間か明示操作の間だけ動く。
- 削除可否は、ゲームの情報パネルの「移動」ボタンの条件を基にした、この mod の判定（`EntityRules.IsDeletable`）で決める（置き物は持ち主のいない静的な物で、マップに最初からあった物でないもの、建物は付属建物でないもの。ゲームは成長型の建物を対象にしないが、欠落していれば作り直されないので削除可とする）。道路・線路・エリアはゲームのツールを通す必要があるため、一覧と「見に行く」だけで削除しない。
- 元に戻しにくい操作（削除・取り除き・記録を消す）は 2 段階で確認する。確認中に件数が変わったら確認を取り消し、2 回目のボタンは 1 回目と反対の右端に置く（連打で実行されないように）。街を読み込み直したら、選択も確認も捨てる（`cityLoads` バインディング）。
- 計測がそろうまでと一時停止中は「原因なし」と言わない。速度の判定は瞬間値ではなく区間の平均で行う。
- 所見は実測値から言えることだけにする。mod で測っていない値（CPU 使用率など）は推測で書かない。
- 職探しの対象条件は、ゲームの `CitizenFindJobSystem` と同じにそろえる（世帯に属し、働いておらず、学生・病気でなく、子どもと高齢者を除く）。観光客と転出中の世帯は除く。
- C# のバインディング名と `mod/ui/src` の名前は一致させる。

### 設計判断

- Core の分離、JSON 1 本のバインディング、経路探しと速度低下の測り方、日英表示、ゲームの更新に弱い箇所は [docs/design/mod-decisions.md](docs/design/mod-decisions.md)。
- DLC の参照の数え方と、カテゴリごとの処置は [docs/design/dlc-removal.md](docs/design/dlc-removal.md)。

## Rust ツールと `tools/`

`cok-inspector`（`src/`）は入力の `.cok` を書き換えず、別名で書き出す。参照位置はゲーム自身の参照記録（`tools/reference-capture`）から得る。構成・不変条件・判断は [docs/design/save-tool.md](docs/design/save-tool.md)。
