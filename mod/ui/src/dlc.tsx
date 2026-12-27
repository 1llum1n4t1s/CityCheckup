// 「DLC・MOD 記録」タブ。C# 側 DlcRemovalSystem の "dlc"（Core の DlcView.ToJson の JSON 文字列）を表示し、
// 探す・見に行く・コンテンツを取り除くを C# 側のトリガー（scanDlc / jumpDlc / removeDlc）へ送る。
// 末尾の「MOD 使用の記録」は別の値 "usedMods"（Core の UsedModsView.ToJson）を表示し、clearUsedMods で記録を消す。
import { React, api } from "./game";
import { useTexts } from "./i18n";
import { parseJson } from "./json";
import { GROUP, colors, fmt, s } from "./style";
import { Button, ConfirmActions, type ScrollMemory, TabFrame } from "./ui";

const dlc$ = api.bindValue<string>(GROUP, "dlc", "{}");

// 「MOD 使用の記録」（C# 側 Core の UsedModsView.ToJson）。
const usedMods$ = api.bindValue<string>(GROUP, "usedMods", "{}");

interface UsedModsReport {
  count?: number;
  names?: string[];
  more?: number;
  cleared?: boolean;
  clearedCount?: number;
}

type DlcAction = "delete" | "rebrand" | "clearModel" | "rebuildDelete" | "listOnly" | "needsDlcDisabled" | "noCandidate" | "moveAway";

interface DlcCategory {
  key: string;
  kind: string;
  action: DlcAction;
  count: number;
  jumps: number;
  // label はゲーム内の表示名（引けなければ null）。
  samples: { name: string; label: string | null; count: number }[];
}

interface DlcContent {
  key: string;
  status: "missing" | "loaded" | "mixed";
  remainsAfter: boolean;
  removable: number;
  blocked: number;
  companies: number;
  categories: DlcCategory[];
}

interface DlcReport {
  state?: "idle" | "scanning" | "ready" | "removing" | "failed";
  last?: {
    content: string;
    deleted: number;
    rebranded: number;
    movedAway?: number;
    routesCleared: number;
    skipped: number;
    skippedBy?: { changed: number; noBrand: number; ownerMissing: number; attached: number };
    orphansCleaned?: number;
    failed?: boolean;
  } | null;
  predicted?: string[];
  contents?: DlcContent[];
}

// mod が取り除ける処置（C# 側 DlcRemoval.IsRemovable と同じ）。
const removable = (a: DlcAction) => a === "delete" || a === "rebrand" || a === "clearModel" || a === "rebuildDelete" || a === "moveAway";

/** 直前の取り除きの結果。0 の項目は出さない。 */
function RemovalResult({ last, t }: { last: NonNullable<DlcReport["last"]>; t: ReturnType<typeof useTexts> }) {
  const by = last.skippedBy;
  const done = [
    last.deleted > 0 && t.doneDeleted(last.deleted),
    last.rebranded > 0 && t.doneRebranded(last.rebranded),
    (last.movedAway ?? 0) > 0 && t.doneMovedAway(last.movedAway ?? 0),
    last.routesCleared > 0 && t.doneRoutes(last.routesCleared),
    (last.orphansCleaned ?? 0) > 0 && t.doneOrphans(last.orphansCleaned ?? 0),
  ].filter(Boolean);
  const skipped = by
    ? [
        by.attached > 0 && t.skippedAttached(by.attached),
        by.ownerMissing > 0 && t.skippedOwnerMissing(by.ownerMissing),
        by.noBrand > 0 && t.skippedNoBrand(by.noBrand),
        by.changed > 0 && t.skippedChanged(by.changed),
      ].filter(Boolean)
    : [];
  const name = t.contentNames[last.content] ?? (last.content || t.dlcAllMissing);
  return (
    <div style={s.section}>
      {last.failed ? (
        <div style={{ color: colors.bad }}>
          <div style={{ fontWeight: "bold" }}>{t.dlcFailed(name)}</div>
          <div>{t.dlcFailedNext}</div>
        </div>
      ) : (
        <div style={{ color: done.length > 0 ? colors.ok : "white", fontWeight: "bold" }}>{done.length > 0 ? t.dlcDone(name) : t.dlcDoneNothing(name)}</div>
      )}
      {last.failed && done.length > 0 && <div style={{ marginTop: "4rem" }}>{t.dlcFailedSoFar}</div>}
      <Bullets items={done} />
      {last.skipped > 0 && (
        <div style={{ marginTop: "6rem" }}>
          <div style={{ color: colors.warn }}>{t.dlcSkipped(last.skipped)}</div>
          <Bullets items={skipped} />
          {!last.failed && <div style={s.sub}>{t.dlcSkippedNext}</div>}
        </div>
      )}
      {!last.failed && done.length > 0 && <div style={{ marginTop: "6rem" }}>{t.dlcAdvanceBeforeSave}</div>}
    </div>
  );
}

function Bullets({ items }: { items: unknown[] }) {
  return (
    <div>
      {items.map((x, i) => (
        <div key={i} style={{ marginTop: "2rem" }}>{`・${x}`}</div>
      ))}
    </div>
  );
}

/** 「MOD 使用の記録」。DLC の一覧とは別の話なので、見出しで分ける。 */
function UsedMods() {
  const t = useTexts();
  const usedText = api.useValue(usedMods$);
  const used = React.useMemo(() => parseJson<UsedModsReport>(usedText, {}), [usedText]);
  const usedCount = used.count ?? 0;
  // 確認に出した記録（確認中でなければ null）。中身が変わったら確認を取り消す。
  const [confirming, setConfirming] = React.useState<string | null>(null);
  const [changed, setChanged] = React.useState(false);
  const valid = confirming === usedText;
  React.useEffect(() => {
    if (confirming !== null && !valid) {
      setConfirming(null);
      setChanged(true);
    }
  }, [confirming, valid]);
  return (
    <div style={s.section}>
      <div style={s.heading}>{t.usedModsHeading}</div>
      <div>{t.usedModsBenefit}</div>
      <div style={{ ...s.sub, marginTop: "4rem" }}>{t.usedModsNote}</div>
      <div style={{ marginTop: "6rem" }}>
        {used.cleared && <div style={{ color: colors.ok }}>{t.usedModsCleared(used.clearedCount ?? 0)}</div>}
        {!used.cleared && <div>{usedCount === 0 ? t.usedModsNone : t.usedModsList(usedCount, (used.names ?? []).join(", "), used.more ?? 0)}</div>}
      </div>
      {!used.cleared && usedCount > 0 && (
        <div>
          {changed && <div style={{ marginTop: "6rem", color: colors.warn }}>{t.countChanged}</div>}
          {confirming !== null && <div style={{ marginTop: "6rem", color: colors.bad }}>{t.usedModsConfirm(usedCount)}</div>}
          {confirming !== null && <div style={s.sub}>{t.undoNote}</div>}
          {confirming !== null ? (
            <ConfirmActions
              label={t.usedModsClear}
              disabled={!valid}
              onCancel={() => setConfirming(null)}
              onConfirm={() => {
                if (valid) {
                  api.trigger(GROUP, "clearUsedMods");
                  setConfirming(null);
                }
              }}
            />
          ) : (
            <div style={s.actions}>
              <Button
                onClick={() => {
                  setChanged(false);
                  setConfirming(usedText);
                }}
              >
                {t.usedModsClear}
              </Button>
            </div>
          )}
        </div>
      )}
    </div>
  );
}

/** 取り除くと起きることの件数。確認に出した後で変わったら、確認をやり直してもらう。 */
function plan(c: DlcContent) {
  // 転出させる企業は件数を企業数（C# の DlcContentView.CompaniesMovingAway）で別に出すので、削除の件数に入れない。
  const sum = (test: (a: DlcAction) => boolean) => c.categories.filter((g) => test(g.action)).reduce((n, g) => n + g.count, 0);
  return {
    deleting: sum((a) => a === "delete" || a === "rebuildDelete"),
    routes: sum((a) => a === "clearModel"),
    rebranding: sum((a) => a === "rebrand"),
    companies: c.companies ?? 0,
    vehicles: c.categories.some((g) => g.kind === "vehicle" && removable(g.action)),
    blocked: c.blocked,
  };
}

export function DlcTab(props: { scroll: ScrollMemory; visit: (trigger: string, key: string, count: number) => void }) {
  const t = useTexts();
  const text = api.useValue(dlc$);
  const report = React.useMemo(() => parseJson<DlcReport>(text, {}), [text]);
  const contents = report.contents ?? [];
  const predicted = report.predicted ?? [];
  // 取り除きは 2 段階（1 回目で確認表示、2 回目で実行）にして押し間違いを防ぐ。確認中のコンテンツと、確認に出した件数。
  const [confirming, setConfirming] = React.useState<{ key: string; plan: string } | null>(null);
  // 確認中に件数が変わって確認を取り消したことの知らせ。
  const [changed, setChanged] = React.useState(false);

  const ready = report.state === "ready";
  const busy = report.state === "scanning" || report.state === "removing";
  const name = (key: string) => t.contentNames[key] ?? key;
  const names = (keys: string[]) => (keys.length === 0 ? t.dlcNone : keys.map(name).join(", "));
  const planKey = (c: DlcContent) => JSON.stringify(plan(c));

  const target = confirming && contents.find((c) => c.key === confirming.key);
  const valid = ready && !!target && planKey(target) === confirming.plan;
  React.useEffect(() => {
    if (confirming && !valid) {
      setConfirming(null);
      setChanged(true);
    }
  }, [confirming, valid]);

  const remove = (c: DlcContent) => {
    // 見せた件数と違う状態では取り除かない（上の effect が確認を取り消す）。
    if (valid && confirming?.key === c.key) {
      api.trigger(GROUP, "removeDlc", c.key);
      setConfirming(null);
    }
  };

  return (
    <TabFrame scroll={props.scroll}>
      <div style={s.row}>
        <div style={{ ...s.heading, ...s.grow }}>{t.dlcHeading}</div>
        <Button
          disabled={busy}
          onClick={() => {
            setConfirming(null);
            setChanged(false);
            api.trigger(GROUP, "scanDlc");
          }}
        >
          {report.state === "idle" || report.state === undefined ? t.scan : t.rescan}
        </Button>
      </div>
      <div style={s.sub}>{t.dlcNote}</div>

      {report.state === "scanning" && <div style={{ marginTop: "8rem" }}>{t.scanning}</div>}
      {report.state === "removing" && <div style={{ marginTop: "8rem" }}>{t.dlcRemoving}</div>}
      {report.state === "failed" && <div style={{ marginTop: "8rem", color: colors.bad }}>{t.scanFailed}</div>}
      {(ready || report.state === "failed") && report.last && <RemovalResult last={report.last} t={t} />}
      {changed && <div style={{ marginTop: "8rem", color: colors.warn }}>{t.countChanged}</div>}
      {ready && contents.length === 0 && predicted.length === 0 && <div style={{ marginTop: "8rem", color: colors.ok }}>{t.dlcNoneNeeded}</div>}
      {ready && (contents.length > 0 || predicted.length > 0) && (
        <div style={{ marginTop: "8rem" }}>
          <div>{t.dlcPredicted(names(predicted))}</div>
          <div style={s.sub}>{t.dlcSummary(contents.length, contents.reduce((n, c) => n + c.categories.reduce((m, g) => m + g.count, 0), 0))}</div>
        </div>
      )}

      {contents.map((c) => {
        const canRemove = c.removable > 0 && c.status !== "loaded";
        const p = plan(c);
        const effects = [
          p.deleting > 0 && t.planDelete(p.deleting),
          p.rebranding > 0 && t.planRebrand(p.rebranding),
          p.routes > 0 && t.planRoutes(p.routes),
          p.companies > 0 && t.planCompanies(p.companies),
          p.vehicles && t.planVehicles,
          p.blocked > 0 && t.planBlocked(p.blocked),
        ].filter(Boolean);
        return (
          <div key={c.key} style={s.section}>
            <div style={s.heading}>{name(c.key)}</div>
            <div style={s.sub}>{c.status !== "loaded" && c.removable === 0 ? t.dlcNothingRemovable : (t.dlcStatus[c.status] ?? c.status)}</div>
            {/* 有効な DLC は、外してから判定し直さないと残るかどうかが決まらない。取り除ける物が無ければ上の文で足りる。 */}
            {c.status !== "loaded" && c.removable > 0 && <div style={s.sub}>{c.remainsAfter ? t.dlcRemainsAfter : t.dlcClearsAfter}</div>}
            {c.categories.map((g) => (
              <div key={g.key} style={{ marginTop: "8rem" }}>
                <div style={s.row}>
                  <div style={s.grow}>{t.dlcCategoryLine(t.dlcKinds[g.kind] ?? g.kind, g.count)}</div>
                  {g.jumps > 0 && (
                    <Button style={{ marginLeft: "8rem" }} onClick={() => props.visit("jumpDlc", g.key, g.jumps)}>
                      {t.goSee}
                    </Button>
                  )}
                </div>
                {!(c.status === "loaded" && g.action === "needsDlcDisabled") && (
                  <div style={{ fontSize: "13rem", color: removable(g.action) ? colors.bar : colors.sub }}>{t.dlcActions[g.action] ?? g.action}</div>
                )}
                {g.samples.map((x) => (
                  <div key={x.name} style={{ ...s.sub, ...s.row, marginTop: "1rem" }}>
                    <div style={{ ...s.grow, ...s.ellipsis }}>{x.label ?? x.name}</div>
                    <div style={{ flexShrink: 0, marginLeft: "8rem" }}>{`×${fmt(x.count)}`}</div>
                  </div>
                ))}
              </div>
            ))}
            {canRemove && confirming?.key === c.key && (
              <div style={{ marginTop: "10rem" }}>
                <div style={{ color: colors.bad, fontWeight: "bold" }}>{t.dlcConfirm(name(c.key))}</div>
                <Bullets items={effects} />
                <div style={{ marginTop: "6rem" }}>{t.dlcSaveFirst}</div>
                <div style={s.sub}>{t.undoNote}</div>
                <ConfirmActions label={t.dlcRemoveNow} disabled={!valid} onCancel={() => setConfirming(null)} onConfirm={() => remove(c)} />
              </div>
            )}
            {canRemove && confirming?.key !== c.key && (
              <div style={s.actions}>
                <Button
                  // 途中で失敗した街には、読み込み直す（または探し直す）まで続けて手を加えない。
                  disabled={!ready || report.last?.failed === true}
                  onClick={() => {
                    setChanged(false);
                    setConfirming({ key: c.key, plan: planKey(c) });
                  }}
                >
                  {t.dlcRemove}
                </Button>
              </div>
            )}
          </div>
        );
      })}

      <UsedMods />
    </TabFrame>
  );
}
