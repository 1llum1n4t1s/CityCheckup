// 「負荷分析」タブ。C# 側 PanelUISystem の "status"（LoadReport.ToJson の JSON 文字列）を表示する。
import { React, api } from "./game";
import { useTexts } from "./i18n";
import { parseJson } from "./json";
import { GROUP, colors, fmt, pct, s } from "./style";
import { Button, Fold, Row, type ScrollMemory, TabFrame } from "./ui";

const status$ = api.bindValue<string>(GROUP, "status", "{}");

// LoadReport.ToJson の形。値が null のときは「まだ数えていない」か「測れない」。
interface Report {
  collecting?: boolean;
  speed?: {
    // 今の瞬間の値。平均は window.actual。
    selected: number | null;
    actual: number | null;
    // 直近の区間（約 10 秒）の平均と内訳。pathfindWait は経路探し待ちで速度を落とした時間の割合。
    window: { actual: number | null; pathfindWait: number | null; simFrameMs: number | null; budgetMs: number | null; pending: number | null; fps: number | null } | null;
  };
  citizens?: number;
  households?: { homeless: number; movingAway: number };
  scanMs?: number | null;
  adviceMs?: number | null;
  pathfind?: {
    perFrame: number | null;
    // workShare: 経路探しの作業量（探索した道の量）に占める割合。successRate: 行き先が見つかった割合。
    sources: { key: string; count: number; perFrame: number | null; workShare: number | null; successRate: number | null }[];
  } | null;
  jobs?: {
    unemployed: number[];
    vacancies: number[];
    reachable: number[];
    commuters: number;
    // reachKm: 足りない職の半分を埋める空きが集まる距離。null は市内の空きを全部足しても届かない。
    hotspots: { unemployed: number; vacancies: number; reachKm: number | null; x: number; y: number; z: number }[];
  } | null;
  verdict?: { kind: "paused" | "measuring" | "slow" | "attention" | "good"; text: string };
  // main: 遅れの主な原因（多くても 1 件）。at: 「見に行く」先（地区の所見だけ）。
  findings?: { main: boolean; text: string; at: [number, number, number] | null }[];
  // 街づくりの助言。null はまだ数えていない。title: 何をするか。text: 根拠と効果。
  advice?: { title: string; text: string; at: [number, number, number] | null }[] | null;
}

type T = ReturnType<typeof useTexts>;

const jumpTo = (x: number, y: number, z: number) => api.trigger(GROUP, "jumpTo", x, y, z);

// 注意の色は「遅い」ときだけに使い、色が付いていれば対応が要ると分かるようにする。
const VERDICT_COLORS: Record<string, string> = { slow: colors.warn, good: colors.ok };

/** 総合判定の 1 行と、主な原因 1 件（囲みで強調）、残りの気づいた点。 */
function Findings({ report, t }: { report: Report; t: T }) {
  const verdict = report.verdict;
  const items = report.findings ?? [];
  if (!verdict) {
    return <div>{t.counting}</div>;
  }
  return (
    <div>
      <div style={{ fontSize: "16rem", fontWeight: "bold", color: VERDICT_COLORS[verdict.kind] ?? "white" }}>{verdict.text}</div>
      {items.map((f, i) => (
        <div
          key={i}
          style={f.main ? { marginTop: "8rem", padding: "8rem 10rem", background: colors.warnBox, borderRadius: "4rem" } : { marginTop: "8rem" }}
        >
          {f.main && <div style={{ color: colors.warn, fontWeight: "bold" }}>{t.mainCause}</div>}
          <div style={{ ...s.row, marginTop: 0 }}>
            <div style={s.grow}>{f.main ? f.text : `・${f.text}`}</div>
            {f.at && (
              <Button style={{ marginLeft: "8rem" }} onClick={() => f.at && jumpTo(...f.at)}>
                {t.goSee}
              </Button>
            )}
          </div>
        </div>
      ))}
    </div>
  );
}

/** 負荷を減らすために何を建てるか（学校・交通・職場・住宅）。 */
function Advice({ report, t }: { report: Report; t: T }) {
  const items = report.advice;
  return (
    <div style={s.section}>
      <div style={s.heading}>{t.adviceHeading}</div>
      {!items && <div style={s.sub}>{t.counting}</div>}
      {items && items.length === 0 && <div style={s.sub}>{t.adviceNone}</div>}
      {(items ?? []).map((a, i) => (
        <div key={i} style={{ marginTop: "8rem" }}>
          <div style={{ ...s.row, marginTop: 0 }}>
            <div style={{ ...s.grow, fontWeight: "bold" }}>{a.title}</div>
            {a.at && (
              <Button style={{ marginLeft: "8rem" }} onClick={() => a.at && jumpTo(...a.at)}>
                {t.goSee}
              </Button>
            )}
          </div>
          <div style={{ ...s.sub, marginTop: "2rem" }}>{a.text}</div>
        </div>
      ))}
    </div>
  );
}

function Speed({ report, t }: { report: Report; t: T }) {
  const sp = report.speed;
  const w = sp?.window;
  return (
    <div style={s.section}>
      <div style={s.heading}>{t.speedHeading}</div>
      <Row label={t.selectedSpeed} value={`×${fmt(sp?.selected, 1)}`} />
      <Row label={t.actualSpeedNow} value={`×${fmt(sp?.actual, 2)}`} />
      {w && (
        <div>
          <div style={{ ...s.sub, marginTop: "8rem" }}>{t.averages}</div>
          <Row label={t.actualSpeed} value={`×${fmt(w.actual, 2)}`} />
          <Row label={t.pathfindWait} value={pct(w.pathfindWait)} />
          <Row label={t.simFrame} value={t.simFrameValue(w.simFrameMs, w.budgetMs)} />
        </div>
      )}
    </div>
  );
}

/** 経路探しの結果がまだ無いときの文。一時停止中は待っても計測が進まない。 */
const waiting = (report: Report, t: T) => ((report.speed?.selected ?? 1) > 0 ? t.counting10s : t.countingPaused);

function Pathfind({ report, t }: { report: Report; t: T }) {
  const p = report.pathfind;
  if (!p) {
    return <div style={s.sub}>{waiting(report, t)}</div>;
  }
  const sources = p.sources.filter((x) => Math.round((x.workShare ?? 0) * 100) > 0);
  return (
    <div>
      <div style={s.sub}>{t.workNote}</div>
      {sources.length === 0 && <div style={{ marginTop: "4rem" }}>{t.pathfindNone}</div>}
      {sources.map((src) => (
        <div key={src.key} style={{ marginTop: "6rem" }}>
          <Row label={t.sources[src.key] ?? src.key} value={pct(src.workShare)} />
          <div style={{ height: "4rem", background: colors.line, marginTop: "2rem" }}>
            <div style={{ height: "4rem", width: `${Math.round((src.workShare ?? 0) * 100)}%`, background: colors.bar }} />
          </div>
        </div>
      ))}
    </div>
  );
}

function pathfindSummary(report: Report, t: T): string {
  const p = report.pathfind;
  if (!p) {
    return waiting(report, t);
  }
  // 作業量の多い順に届く。
  const top = p.sources[0];
  return top && Math.round((top.workShare ?? 0) * 100) > 0 ? t.pathfindTop(t.sources[top.key] ?? top.key, pct(top.workShare)) : t.pathfindNone;
}

const total = (values: number[]) => values.reduce((a, b) => a + b, 0);

/** 学歴別などの 3 列の表の 1 行。 */
function Cells({ cells, style }: { cells: any[]; style?: any }) {
  return (
    <div style={{ ...s.row, ...style }}>
      <div style={{ width: "36%" }}>{cells[0]}</div>
      <div style={{ width: "28%", textAlign: "right" }}>{cells[1]}</div>
      <div style={{ width: "36%", textAlign: "right" }}>{cells[2]}</div>
    </div>
  );
}

function Jobs({ report, t }: { report: Report; t: T }) {
  const j = report.jobs;
  if (!j) {
    return <div style={s.sub}>{t.counting}</div>;
  }
  const levels = t.levels
    .map((label, i) => ({ label, seekers: j.unemployed[i] ?? 0, reachable: j.reachable[i] ?? 0 }))
    .filter((x) => x.seekers > 0);
  return (
    <div>
      {levels.length === 0 && <div>{t.seekersNone}</div>}
      {levels.length > 0 && (
        <div>
          <Cells style={s.sub} cells={[t.education, t.seekers, t.reachable]} />
          {levels.map((x) => {
            const short = x.reachable < x.seekers;
            return (
              <Cells
                key={x.label}
                cells={[x.label, fmt(x.seekers), <div style={{ color: short ? colors.warn : "white" }}>{short ? t.shortage(x.reachable) : fmt(x.reachable)}</div>]}
              />
            );
          })}
          <div style={{ ...s.sub, marginTop: "4rem" }}>{t.reachableNote}</div>
        </div>
      )}
      {j.commuters > 0 && <div style={{ ...s.sub, marginTop: "4rem" }}>{t.commuters(j.commuters)}</div>}
      {j.hotspots.length > 0 && (
        <div style={{ marginTop: "10rem" }}>
          <div style={s.heading}>{t.hotspotsHeading}</div>
          {j.hotspots.map((h, i) => (
            <div key={i} style={{ ...s.row, marginTop: "6rem" }}>
              <div style={s.grow}>
                <div>{t.hotspot(i + 1, h.unemployed, h.vacancies)}</div>
                <div style={s.sub}>{t.hotspotReach(h.reachKm)}</div>
              </div>
              <Button style={{ marginLeft: "8rem" }} onClick={() => jumpTo(h.x, h.y, h.z)}>
                {t.goSee}
              </Button>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

function People({ report, t }: { report: Report; t: T }) {
  const h = report.households;
  return (
    <div>
      <Row label={t.citizens} value={t.people(report.citizens)} />
      {(h?.homeless ?? 0) > 0 && <Row label={t.homeless} value={fmt(h?.homeless)} />}
      {(h?.movingAway ?? 0) > 0 && <Row label={t.movingAway} value={fmt(h?.movingAway)} />}
    </div>
  );
}

/** ふだんの診断には要らない数値。詳しく調べたい人だけが開く。 */
function Details({ report, t }: { report: Report; t: T }) {
  const w = report.speed?.window;
  const p = report.pathfind;
  const sources = p ? p.sources.filter((x) => x.count > 0) : [];
  return (
    <div>
      <Row label={t.pending} value={t.count(w?.pending ?? null)} />
      <Row label={t.requestsPerFrame} value={t.count(p?.perFrame ?? null, 1)} />
      <Row label={t.fps} value={`${fmt(w?.fps, 0)} fps`} />
      <Row label={t.scanTime} value={`${fmt(report.scanMs, 0)} ms`} />
      <Row label={t.adviceScanTime} value={`${fmt(report.adviceMs, 0)} ms`} />
      {sources.length > 0 && (
        <div style={{ marginTop: "8rem" }}>
          <Cells style={s.sub} cells={[t.sourceColumn, t.perFrameColumn, t.successColumn]} />
          {sources.map((x) => (
            <Cells key={x.key} cells={[t.sources[x.key] ?? x.key, fmt(x.perFrame, 1), pct(x.successRate)]} />
          ))}
        </div>
      )}
    </div>
  );
}

/** C# から負荷の値が届いたか（UI が表示できたことの確認に使う）。 */
export function loadReady(): boolean {
  const text = api.useValue(status$);
  return text !== "{}";
}

/** 「負荷分析」タブの中身。診断と速度は常に見せ、ほかは要約の 1 行から開く。 */
export function LoadTab(props: { scroll: ScrollMemory; folds: Record<string, boolean>; setFolds: (value: Record<string, boolean>) => void }) {
  const t = useTexts();
  const statusText = api.useValue(status$);
  const report = React.useMemo(() => parseJson<Report>(statusText, {}), [statusText]);
  const { folds, setFolds } = props;
  const fold = (key: string) => ({ open: folds[key] === true, onToggle: () => setFolds({ ...folds, [key]: !folds[key] }) });
  const j = report.jobs;
  const h = report.households;
  return (
    <TabFrame scroll={props.scroll}>
      <Findings report={report} t={t} />
      <Advice report={report} t={t} />
      <Speed report={report} t={t} />
      <Fold title={t.pathfindHeading} summary={pathfindSummary(report, t)} {...fold("pathfind")}>
        <Pathfind report={report} t={t} />
      </Fold>
      <Fold title={t.jobsHeading} summary={j ? t.jobsSummary(total(j.unemployed), total(j.vacancies)) : t.counting} {...fold("jobs")}>
        <Jobs report={report} t={t} />
      </Fold>
      <Fold title={t.householdsHeading} summary={t.householdsSummary(report.citizens, h?.homeless ?? 0, h?.movingAway ?? 0)} {...fold("people")}>
        <People report={report} t={t} />
      </Fold>
      <Fold title={t.detailsHeading} summary={t.detailsSummary} {...fold("details")}>
        <Details report={report} t={t} />
      </Fold>
    </TabFrame>
  );
}
