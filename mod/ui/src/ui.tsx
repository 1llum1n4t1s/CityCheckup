// タブをまたいで使う部品（ボタン・見出しつきの行・開閉する節・スクロールする枠）。
import { React } from "./game";
import { useTexts } from "./i18n";
import { colors, s } from "./style";

type ButtonKind = "normal" | "danger" | "tab" | "tabActive" | "plain";

// [通常, ホバー, 押している間]
const BACKGROUNDS: Record<ButtonKind, [string, string, string]> = {
  normal: [colors.button, colors.buttonHover, colors.buttonActive],
  danger: [colors.danger, colors.dangerHover, colors.dangerActive],
  tab: ["transparent", colors.button, colors.buttonActive],
  tabActive: [colors.tabActive, colors.tabActive, colors.tabActive],
  plain: ["transparent", "rgba(255, 255, 255, 0.1)", "rgba(255, 255, 255, 0.05)"],
};

/**
 * 共通のボタン。CSS ファイルを持たない（インライン指定だけの）ため、ホバー・押下・フォーカスの見た目は state で切り替える。
 */
export function Button(props: { onClick: () => void; children?: any; kind?: ButtonKind; disabled?: boolean; style?: any; aria?: Record<string, unknown> }) {
  const [hover, setHover] = React.useState(false);
  const [pressed, setPressed] = React.useState(false);
  const [focus, setFocus] = React.useState(false);
  const disabled = props.disabled === true;
  // 無効になったボタンにはマウスやフォーカスが離れた知らせが届かないことがあるので、見た目の状態を戻しておく。
  React.useEffect(() => {
    if (disabled) {
      setHover(false);
      setPressed(false);
      setFocus(false);
    }
  }, [disabled]);
  const [normal, hovered, active] = BACKGROUNDS[props.kind ?? "normal"];
  return (
    <button
      {...props.aria}
      disabled={disabled}
      onClick={() => !disabled && props.onClick()}
      onMouseEnter={() => setHover(true)}
      onMouseLeave={() => {
        setHover(false);
        setPressed(false);
      }}
      onMouseDown={() => setPressed(true)}
      onMouseUp={() => setPressed(false)}
      onFocus={() => setFocus(true)}
      onBlur={() => setFocus(false)}
      style={{
        pointerEvents: "auto",
        flexShrink: 0,
        minHeight: "28rem",
        padding: "4rem 12rem",
        color: "white",
        borderRadius: "3rem",
        fontSize: "14rem",
        // 枠は常に取り、フォーカスで色だけ変える（大きさが変わって並びがずれないように）。
        border: `2rem solid ${focus && !disabled ? "white" : "transparent"}`,
        background: disabled ? normal : pressed ? active : hover ? hovered : normal,
        opacity: disabled ? 0.45 : 1,
        ...props.style,
      }}
    >
      {props.children}
    </button>
  );
}

/**
 * 確認の 2 回目のボタン。「やめる」を左、実行を右端に置く。1 回目のボタンは左端にあるので、
 * 上の文が何行に折り返しても、同じ場所を続けて押しただけでは実行されない。
 */
export function ConfirmActions(props: { label: string; disabled?: boolean; onCancel: () => void; onConfirm: () => void }) {
  const t = useTexts();
  return (
    <div style={{ ...s.actions, flexWrap: "nowrap", justifyContent: "space-between" }}>
      <Button onClick={props.onCancel}>{t.cancel}</Button>
      <Button kind="danger" disabled={props.disabled} onClick={props.onConfirm}>
        {props.label}
      </Button>
    </div>
  );
}

export function Row(props: { label: any; value: any }) {
  return (
    <div style={s.row}>
      <div style={s.grow}>{props.label}</div>
      <div style={{ flexShrink: 0, marginLeft: "8rem" }}>{props.value}</div>
    </div>
  );
}

/** 見出しのボタンで開閉する節。閉じている間も要約の 1 行は見せる。 */
export function Fold(props: { title: string; summary: string; open: boolean; onToggle: () => void; children?: any }) {
  const t = useTexts();
  return (
    <div style={s.section}>
      <div style={s.row}>
        <div style={s.grow}>
          <div style={{ fontSize: "15rem", fontWeight: "bold" }}>{props.title}</div>
          <div style={s.sub}>{props.summary}</div>
        </div>
        <Button style={{ marginLeft: "8rem" }} aria={{ "aria-expanded": props.open }} onClick={props.onToggle}>
          {props.open ? t.foldClose : t.foldOpen}
        </Button>
      </div>
      {props.open && <div style={{ marginTop: "6rem" }}>{props.children}</div>}
    </div>
  );
}

/** スクロール位置の置き場所。選択中にパネルを畳んで戻っても続きから見られるよう、Root が持つ。 */
export type ScrollMemory = { current: number };

/**
 * タブの中身。中身だけをスクロールさせ、タブの列（上）と操作の帯（下）は動かさない。
 * 高さは flex の縮みに頼らず、帯の有無で決めた上限で抑える（ゲームの下のツールバーにかからない程度）。
 */
export function TabFrame(props: { scroll: ScrollMemory; footer?: any; children?: any }) {
  const t = useTexts();
  const body = React.useRef<any>(null);
  const [more, setMore] = React.useState(false);

  React.useEffect(() => {
    // 1 回目が並べ終わる前で 0 に丸められると onScroll が置き場所を上書きするので、戻す先を控えておく。
    const target = props.scroll.current;
    const restore = () => {
      if (body.current) {
        body.current.scrollTop = target;
      }
    };
    restore();
    // 付けた直後は並べ終わっていないことがあるので、次のフレームでもう一度合わせる。
    const frame = requestAnimationFrame(restore);
    // 中身は C# の値で伸び縮みするので、続きがあるかは一定間隔で見直す。
    const timer = setInterval(() => {
      const e = body.current;
      if (e) {
        setMore(e.scrollHeight - e.clientHeight - e.scrollTop > 8);
      }
    }, 300);
    return () => {
      cancelAnimationFrame(frame);
      clearInterval(timer);
    };
  }, []);

  return (
    <div>
      <div style={{ position: "relative" }}>
        <div
          ref={body}
          onScroll={() => {
            if (body.current) {
              props.scroll.current = body.current.scrollTop;
            }
          }}
          style={{ maxHeight: props.footer ? "56vh" : "70vh", overflowY: "scroll", paddingRight: "6rem" }}
        >
          {props.children}
        </div>
        {more && (
          <div
            style={{
              pointerEvents: "none",
              position: "absolute",
              left: 0,
              right: 0,
              bottom: 0,
              paddingTop: "16rem",
              paddingBottom: "2rem",
              textAlign: "center",
              fontSize: "13rem",
              background: "linear-gradient(to bottom, rgba(24, 33, 51, 0), rgb(24, 33, 51) 55%)",
            }}
          >
            {t.moreBelow}
          </div>
        )}
      </div>
      {props.footer}
    </div>
  );
}
