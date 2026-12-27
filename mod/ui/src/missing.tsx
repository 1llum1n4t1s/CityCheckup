// 「欠落アセット」タブ。C# 側 MissingAssetSystem の "missing"（MissingAssets.ToJson の JSON 文字列）を表示し、
// 探す・見に行く・選んで消すを C# 側のトリガーへ送る。
import { React, api } from "./game";
import { useTexts } from "./i18n";
import { parseJson } from "./json";
import { GROUP, colors, s } from "./style";
import { Button, ConfirmActions, type ScrollMemory, TabFrame } from "./ui";

const missing$ = api.bindValue<string>(GROUP, "missing", "{}");

interface MissingGroup {
  key: string;
  type: string;
  name: string;
  // ゲーム内の表示名。引けなければ null。
  label: string | null;
  kind: "building" | "object" | "net" | "area";
  count: number;
  deletable: number;
}

interface MissingReport {
  state?: "idle" | "scanning" | "ready" | "deleting" | "failed";
  total?: number;
  lastDeleted?: number | null;
  groups?: MissingGroup[];
}

export function MissingTab(props: {
  scroll: ScrollMemory;
  // 選んだグループ（key）。
  selected: Record<string, boolean>;
  setSelected: (value: Record<string, boolean>) => void;
  visit: (trigger: string, key: string, count: number) => void;
}) {
  const { selected, setSelected } = props;
  const t = useTexts();
  const text = api.useValue(missing$);
  const report = React.useMemo(() => parseJson<MissingReport>(text, {}), [text]);
  const groups = report.groups ?? [];
  // 削除は 2 段階（1 回目で確認表示、2 回目で実行）にして押し間違いを防ぐ。確認に出した件数（確認中でなければ null）。
  const [confirming, setConfirming] = React.useState<number | null>(null);
  // 確認中に件数が変わって確認を取り消したことの知らせ。
  const [changed, setChanged] = React.useState(false);

  const ready = report.state === "ready";
  const busy = report.state === "scanning" || report.state === "deleting";
  const selectable = groups.filter((g) => g.deletable > 0);
  const chosen = selectable.filter((g) => selected[g.key]);
  const chosenCount = chosen.reduce((n, g) => n + g.deletable, 0);

  React.useEffect(() => {
    if (confirming !== null && (!ready || confirming !== chosenCount)) {
      setConfirming(null);
      setChanged(true);
    }
  }, [confirming, ready, chosenCount]);

  const select = (next: Record<string, boolean>) => {
    setConfirming(null);
    setChanged(false);
    setSelected(next);
  };

  const remove = () => {
    // 見せた件数と違う状態では消さない（上の effect が確認を取り消す）。
    if (ready && confirming === chosenCount) {
      api.trigger(GROUP, "deleteMissing", chosen.map((g) => g.key).join("\n"));
      select({});
    }
  };

  const footer = chosenCount > 0 && (
    <div style={s.section}>
      <div style={{ color: confirming !== null ? colors.bad : "white" }}>
        {confirming !== null ? t.confirmDelete(confirming) : t.selectedCount(chosenCount)}
      </div>
      {confirming !== null && <div style={s.sub}>{t.undoNote}</div>}
      {changed && <div style={{ color: colors.warn }}>{t.countChanged}</div>}
      {confirming !== null ? (
        <ConfirmActions label={t.deleteNow} disabled={!ready} onCancel={() => setConfirming(null)} onConfirm={remove} />
      ) : (
        <div style={s.actions}>
          <Button
            disabled={!ready}
            onClick={() => {
              setChanged(false);
              setConfirming(chosenCount);
            }}
          >
            {t.deleteSelected}
          </Button>
        </div>
      )}
    </div>
  );

  return (
    <TabFrame scroll={props.scroll} footer={footer || undefined}>
      <div style={s.row}>
        <div style={{ ...s.heading, ...s.grow }}>{t.missingHeading}</div>
        <Button
          disabled={busy}
          onClick={() => {
            setConfirming(null);
            setChanged(false);
            api.trigger(GROUP, "scanMissing");
          }}
        >
          {report.state === "idle" || report.state === undefined ? t.scan : t.rescan}
        </Button>
      </div>
      <div style={s.sub}>{t.missingNote}</div>

      {report.state === "scanning" && <div style={{ marginTop: "8rem" }}>{t.scanning}</div>}
      {report.state === "failed" && <div style={{ marginTop: "8rem", color: colors.bad }}>{t.scanFailed}</div>}
      {report.state === "deleting" && <div style={{ marginTop: "8rem" }}>{t.deletedRefreshing(report.lastDeleted ?? 0)}</div>}
      {ready && typeof report.lastDeleted === "number" && (
        <div style={{ marginTop: "8rem", color: report.lastDeleted > 0 ? colors.ok : "white" }}>{t.deletedJustNow(report.lastDeleted)}</div>
      )}
      {/* 選んだ物が 1 つも残らないと下の帯が消えるので、知らせはここに出す。 */}
      {changed && !footer && <div style={{ marginTop: "8rem", color: colors.warn }}>{t.countChanged}</div>}
      {ready && groups.length === 0 && <div style={{ marginTop: "8rem", color: colors.ok }}>{t.missingNone}</div>}
      {groups.length > 0 && (
        <div style={{ marginTop: "8rem" }}>
          <div>{t.missingSummary(groups.length, report.total ?? 0)}</div>
          {selectable.length > 0 && (
            <div style={s.actions}>
              <Button
                disabled={busy || chosen.length === selectable.length}
                style={{ marginRight: "8rem" }}
                onClick={() => select(Object.fromEntries(selectable.map((g) => [g.key, true])))}
              >
                {t.selectAll}
              </Button>
              <Button disabled={busy || chosen.length === 0} onClick={() => select({})}>
                {t.selectNone}
              </Button>
            </div>
          )}
        </div>
      )}

      {groups.map((g) => {
        const can = g.deletable > 0;
        const name = g.label ?? g.name;
        const title = (
          <div style={{ ...s.grow, textAlign: "left" }}>
            <div style={s.ellipsis}>{name === "" ? t.unknownName : name}</div>
          </div>
        );
        return (
          <div key={g.key} style={s.section}>
            <div style={s.row}>
              {can ? (
                <Button
                  kind="plain"
                  disabled={busy}
                  aria={{ role: "checkbox", "aria-checked": selected[g.key] === true }}
                  style={{ ...s.grow, display: "flex", flexDirection: "row", alignItems: "center", minHeight: "32rem", padding: "4rem 6rem" }}
                  onClick={() => select({ ...selected, [g.key]: !selected[g.key] })}
                >
                  {/* ゲームのフォントに ☐☑ が無いので、枠と塗りでチェック欄を描く。 */}
                  <div
                    style={{
                      flexShrink: 0,
                      width: "16rem",
                      height: "16rem",
                      marginRight: "8rem",
                      border: "2rem solid white",
                      borderRadius: "2rem",
                      background: selected[g.key] ? colors.bar : "transparent",
                    }}
                  />
                  {title}
                </Button>
              ) : (
                // 消せない物にはチェック欄を出さない（字の位置は、消せる物の行とそろえる）。
                <div style={{ ...s.grow, display: "flex", flexDirection: "row", paddingLeft: "32rem", color: colors.sub }}>{title}</div>
              )}
              <Button style={{ marginLeft: "8rem" }} onClick={() => props.visit("jumpMissing", g.key, g.count)}>
                {t.goSee}
              </Button>
            </div>
            <div style={{ ...s.sub, paddingLeft: "32rem" }}>
              <div>{t.groupDetail(t.kinds[g.kind] ?? g.kind, g.count, g.deletable)}</div>
              {g.label !== null && <div>{t.originalName(g.name)}</div>}
            </div>
          </div>
        );
      })}
    </TabFrame>
  );
}
