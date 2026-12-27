// パネル全体で共通の定数・書式・見た目。

// C# 側 PanelUISystem.Group と一致させること。
export const GROUP = "cityCheckup";

// ゲームの UI エンジン（Coherent Gameface）は toLocaleString の書式指定を無視するため、桁区切りは自前で付ける。
export function fmt(n: number | null | undefined, digits = 0): string {
  if (n === null || n === undefined || !isFinite(n)) {
    return "—";
  }
  const [int, frac] = n.toFixed(digits).split(".");
  const grouped = int.replace(/\B(?=(\d{3})+(?!\d))/g, ",");
  return frac ? `${grouped}.${frac}` : grouped;
}

export const pct = (n: number | null | undefined) => (n === null || n === undefined ? "—" : `${Math.round(n * 100)}%`);

export const colors = {
  panel: "rgba(24, 33, 51, 0.95)",
  line: "rgba(255, 255, 255, 0.15)",
  sub: "rgba(255, 255, 255, 0.75)",
  // 色の役割: 成功=ok、注意=warn、失敗と取り返しのつかない操作=bad。
  ok: "#a5d6a7",
  warn: "#ffb74d",
  bad: "#ff8a80",
  // 主な原因の囲み。
  warnBox: "rgba(255, 183, 77, 0.16)",
  bar: "#4fc3f7",
  button: "rgba(79, 195, 247, 0.25)",
  buttonHover: "rgba(79, 195, 247, 0.4)",
  buttonActive: "rgba(79, 195, 247, 0.15)",
  // 2 段階確認の 2 回目のボタン。
  danger: "rgb(176, 58, 32)",
  dangerHover: "rgb(200, 70, 40)",
  dangerActive: "rgb(140, 44, 24)",
  tabActive: "rgb(28, 78, 104)",
};

// 文字は 1080p で 13〜15 px、ボタンの高さは 28 px 以上にそろえる（1rem = 画面の高さの 1/1080）。
export const s = {
  panel: {
    pointerEvents: "auto",
    margin: "0 6rem",
    padding: "10rem 14rem",
    width: "460rem",
    background: colors.panel,
    color: "white",
    borderRadius: "4rem",
    fontSize: "14rem",
  },
  section: { marginTop: "12rem", paddingTop: "10rem", borderTop: `1rem solid ${colors.line}` },
  heading: { fontSize: "15rem", fontWeight: "bold", marginBottom: "4rem" },
  row: { display: "flex", flexDirection: "row", justifyContent: "space-between", alignItems: "center", marginTop: "3rem" },
  // 行の中で、残りの幅を使う側。長い名前で隣のボタンを押し出さない。
  grow: { flex: "1 1 0", minWidth: 0 },
  // 長い名前は 1 行に収め、はみ出す分を省く。
  ellipsis: { overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" },
  sub: { color: colors.sub, fontSize: "13rem" },
  // ボタンを横に並べる行。
  actions: { display: "flex", flexDirection: "row", flexWrap: "wrap", alignItems: "center", marginTop: "6rem" },
};
