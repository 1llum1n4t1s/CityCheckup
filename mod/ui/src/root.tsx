// 開閉ボタンと、タブで切り替えるパネル本体（「負荷分析」「欠落アセット」「DLC・MOD 記録」）。
import { React, api } from "./game";
import { DlcTab } from "./dlc";
import { MissingTab } from "./missing";
import { LoadTab, loadReady } from "./panel";
import { useTexts } from "./i18n";
import { GROUP, colors, s } from "./style";
import { Button } from "./ui";

// 動作確認用（Mods\CityCheckup\debug-* があるとき）。パネルを開いた状態・指定のタブで始める。
const debugOpen$ = api.bindValue<boolean>(GROUP, "debugOpen", false);
const debugTab$ = api.bindValue<string>(GROUP, "debugTab", "load");
// ゲームで何かを選択中か（選択中はゲームの情報パネルと重なるので、こちらのパネルを畳む）。
const hasSelection$ = api.bindValue<boolean>(GROUP, "hasSelection", false);
// 開閉キーが押された回数。-1 は C# の値がまだ届いていない印。
const toggleRequests$ = api.bindValue<number>(GROUP, "toggleRequests", -1);
// 街を読み込んだ回数。
const cityLoads$ = api.bindValue<number>(GROUP, "cityLoads", 0);

type Tab = "load" | "missing" | "dlc";

// タブの表示名は言語ごとの文言（i18n.ts）から引く。
const TABS: { key: Tab; label: (t: ReturnType<typeof useTexts>) => string }[] = [
  { key: "load", label: (t) => t.tabLoad },
  { key: "missing", label: (t) => t.tabMissing },
  { key: "dlc", label: (t) => t.tabDlc },
];

/** 開閉ボタンの印。ゲームのフォントに頼らず、箱 2 つで十字を描く。 */
function Mark() {
  const bar = { position: "absolute", background: "white", borderRadius: "1rem" };
  return (
    <div style={{ position: "relative", width: "20rem", height: "20rem", marginRight: "8rem", borderRadius: "4rem", background: colors.tabActive }}>
      <div style={{ ...bar, left: "8rem", top: "4rem", width: "4rem", height: "12rem" }} />
      <div style={{ ...bar, left: "4rem", top: "8rem", width: "12rem", height: "4rem" }} />
    </div>
  );
}

/**
 * 初めて C# の値が届いたら、表示できたことを C# 側へ知らせる（Player.log で確認するため）。
 * 毎秒変わる値を待つので、パネル全体を描き直さないよう別の部品にする。
 */
function MountReport(props: { onReported: () => void }) {
  const ready = loadReady();
  React.useEffect(() => {
    if (ready) {
      api.trigger(GROUP, "uiMounted", "root");
      props.onReported();
    }
  }, [ready]);
  return null;
}

export function Root() {
  const texts = useTexts();
  const debugOpen = api.useValue(debugOpen$);
  const debugTab = api.useValue(debugTab$);
  const hasSelection = api.useValue(hasSelection$);
  const toggleRequests = api.useValue(toggleRequests$);
  const [open, setOpen] = React.useState(false);
  const [reported, setReported] = React.useState(false);
  const [tab, setTab] = React.useState<Tab>("load");

  // 「見に行く」で選択中になるとタブの部品は外れる。戻ったときに続きから操作できるよう、残したい状態はここで持つ
  // （削除などの確認中の状態は、戻ったときに残らないほうが安全なので各タブが持つ）。
  const [selected, setSelected] = React.useState<Record<string, boolean>>({});
  const [cursor, setCursor] = React.useState<Record<string, number>>({});
  const [folds, setFolds] = React.useState<Record<string, boolean>>({});
  const scroll = React.useRef(0);
  const seenToggles = React.useRef(-1);

  // 別の街を読み込んだら、前の街で選んだ物・巡回の続き・スクロール位置を捨てる
  // （確認中の状態は、タブの key に回数を入れて部品ごと作り直すことで消す）。
  const cityLoads = api.useValue(cityLoads$);
  const seenCity = React.useRef(cityLoads);
  if (seenCity.current !== cityLoads) {
    seenCity.current = cityLoads;
    scroll.current = 0;
  }
  React.useEffect(() => {
    setSelected({});
    setCursor({});
  }, [cityLoads]);

  // ゲームで何かを選択中のときは、選択を解かないとパネルが見えない。
  const show = () => {
    if (hasSelection) {
      api.trigger(GROUP, "clearSelection");
    }
    setOpen(true);
  };

  const changeTab = (next: Tab) => {
    if (next !== tab) {
      scroll.current = 0;
      setTab(next);
    }
  };

  // 「見に行く」。押すたびに次の場所へ進む（番号は C# 側が件数で割った余りを使う）。
  const visit = (trigger: string, key: string, count: number) => {
    const id = `${trigger}|${key}`;
    const i = (cursor[id] ?? 0) % Math.max(1, count);
    api.trigger(GROUP, trigger, key, i);
    setCursor({ ...cursor, [id]: i + 1 });
  };

  React.useEffect(() => {
    if (debugOpen) {
      setOpen(true);
      setTab(debugTab === "missing" || debugTab === "dlc" ? debugTab : "load");
    }
  }, [debugOpen, debugTab]);

  React.useEffect(() => {
    const first = seenToggles.current < 0;
    const changed = toggleRequests !== seenToggles.current;
    seenToggles.current = toggleRequests;
    if (first || !changed) {
      return;
    }
    if (open && !hasSelection) {
      setOpen(false);
    } else {
      show();
    }
  }, [toggleRequests]);

  // 負荷の集計は「負荷分析」タブが見えている間だけ動かす（選択中に畳んでいる間も止める）。
  React.useEffect(() => {
    api.trigger(GROUP, "setOpen", open && !hasSelection && tab === "load");
  }, [open, hasSelection, tab]);
  // ゲームが画面からこの部品ごと外したときも止める。上の effect の後始末にすると、切り替えのたびに
  // 計測の区間が最初からになるため、外れるときだけ動く effect に分ける。
  React.useEffect(() => () => api.trigger(GROUP, "setOpen", false), []);

  const folded = open && hasSelection;
  return (
    <div style={{ display: "flex", flexDirection: "column", alignItems: "flex-start" }}>
      {!reported && <MountReport onReported={() => setReported(true)} />}
      <div style={{ display: "flex", flexDirection: "row", alignItems: "center", margin: "6rem", background: colors.panel, borderRadius: "4rem" }}>
        <Button
          kind="plain"
          style={{ display: "flex", flexDirection: "row", alignItems: "center", minHeight: "32rem" }}
          aria={{ "aria-expanded": open && !folded }}
          onClick={() => (open && !folded ? setOpen(false) : show())}
        >
          <Mark />
          <div>{folded ? texts.toggleReturn : texts.toggle}</div>
        </Button>
        {folded && (
          <Button kind="plain" style={{ minHeight: "32rem" }} onClick={() => setOpen(false)}>
            {texts.close}
          </Button>
        )}
      </div>
      {open && !hasSelection && (
        <div style={s.panel}>
          <div style={{ display: "flex", flexDirection: "row", marginBottom: "10rem" }}>
            {TABS.map((t) => (
              <Button
                key={t.key}
                kind={t.key === tab ? "tabActive" : "tab"}
                aria={{ "aria-pressed": t.key === tab }}
                style={{
                  marginRight: "6rem",
                  fontWeight: t.key === tab ? "bold" : "normal",
                }}
                onClick={() => changeTab(t.key)}
              >
                <div>{t.label(texts)}</div>
                {/* 色だけに頼らず、下線でも選択中のタブを示す。 */}
                <div style={{ height: "3rem", marginTop: "2rem", background: t.key === tab ? colors.bar : "transparent" }} />
              </Button>
            ))}
          </div>
          {tab === "load" ? (
            <LoadTab key={`load-${cityLoads}`} scroll={scroll} folds={folds} setFolds={setFolds} />
          ) : tab === "missing" ? (
            <MissingTab key={`missing-${cityLoads}`} scroll={scroll} selected={selected} setSelected={setSelected} visit={visit} />
          ) : (
            <DlcTab key={`dlc-${cityLoads}`} scroll={scroll} visit={visit} />
          )}
        </div>
      )}
    </div>
  );
}
