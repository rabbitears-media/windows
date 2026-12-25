// The pieces the desktop pages share: icons, server art, the watch mark and
// progress bar, title cards, and playing or opening a title.
import type { Item } from "@rabbit-ears/core/data";
import type { WatchStep } from "@rabbit-ears/core/watched";
import { Play } from "lucide-static";
import { useCallback, useEffect, useRef, useState, type CSSProperties } from "react";
import { playParams, titlePlay, type PlayRequest } from "../shared/app/play-key";
import { useImage } from "../shared/ui/image";
import { useModel } from "../shared/ui/model-context";
import { useNav } from "./nav";

export function Svg({ svg, size = 18 }: { svg: string; size?: number }) {
  const sized = svg
    .replace(/width="24"/, `width="${size}"`)
    .replace(/height="24"/, `height="${size}"`);
  return <span className="svg" aria-hidden dangerouslySetInnerHTML={{ __html: sized }} />;
}

/**
 * The watched mark: a full dot unwatched, a ring with a filled wedge of what
 * is left partly, the ring alone watched, as the core package's watchIcon names.
 */
export function WatchMark({ step, size = 16 }: { step: WatchStep; size?: number }) {
  const r = 10;
  const left = (100 - step) / 100;
  const end = 2 * Math.PI * left;
  const x = 12 + r * Math.sin(end);
  const y = 12 - r * Math.cos(end);
  const wedge =
    step <= 0 || step >= 100
      ? undefined
      : `M12 12 L12 ${12 - r} A${r} ${r} 0 ${left > 0.5 ? 1 : 0} 1 ${x.toFixed(2)} ${y.toFixed(2)} Z`;
  return (
    <svg
      className="watch-mark"
      width={size}
      height={size}
      viewBox="0 0 24 24"
      aria-label={step >= 100 ? "Watched" : step <= 0 ? "Unwatched" : `${step}% watched`}
    >
      <circle
        cx="12"
        cy="12"
        r={r}
        fill={step <= 0 ? "currentColor" : "none"}
        stroke="currentColor"
        strokeWidth="2.5"
      />
      {wedge && <path d={wedge} fill="currentColor" />}
    </svg>
  );
}

/** The corner mark of how much is watched; none once watched or for what has no state. */
export function WatchDot({ step }: { step?: WatchStep }) {
  if (step === undefined || step >= 100) return null;
  return (
    <span className="watch-dot">
      <WatchMark step={step} size={12} />
    </span>
  );
}

export function Bar({ value }: { value?: number }) {
  if (!value) return null;
  return (
    <div className="bar">
      <div style={{ width: `${Math.min(1, value) * 100}%` }} />
    </div>
  );
}

/** A server image filling its box, read once the box comes near the screen. */
export function Art({ path }: { path?: string }) {
  const box = useRef<HTMLDivElement>(null);
  // Without IntersectionObserver, as in the unit tests' DOM, every image is read at once.
  const [near, setNear] = useState(() => typeof IntersectionObserver === "undefined");
  useEffect(() => {
    const node = box.current;
    if (!node || near) return;
    const watch = new IntersectionObserver(
      (seen) => seen.some((s) => s.isIntersecting) && setNear(true),
      { rootMargin: "600px" },
    );
    watch.observe(node);
    return () => watch.disconnect();
  }, [near]);
  const src = useImage(useModel(), near ? path : undefined);
  return (
    <div ref={box} className="art">
      {src && <img src={src} alt="" draggable={false} />}
    </div>
  );
}

export type Shape = "poster" | "wide";

export interface CardProps {
  title: string;
  line?: string;
  /** Server-relative. */
  art?: string;
  shape?: Shape;
  step?: WatchStep;
  progress?: number;
  onOpen: () => void;
  /** The play button over the art, shown on hover and focus, and always on a touch screen. */
  onPlay?: () => void;
  /** The play button shows always, as on Next up. */
  plays?: boolean;
  width?: number;
}

/** A title's card: a click opens it, its play button plays it as its page's Play or Resume would. */
export function Card(p: CardProps) {
  const shape = p.shape ?? "poster";
  const progress = p.progress && (p.step ?? 0) < 100 ? p.progress : 0;
  const style: CSSProperties | undefined = p.width ? { width: p.width } : undefined;
  return (
    <div className={`tile tile-${shape}` + (p.plays ? " plays" : "")} style={style}>
      <button className="tile-open" aria-label={p.title} onClick={p.onOpen}>
        <div className="tile-art">
          <Art path={p.art} />
          <WatchDot step={p.step} />
          <Bar value={progress} />
        </div>
        <div className="tile-title">{p.title}</div>
        {p.line ? <div className="tile-line">{p.line}</div> : null}
      </button>
      {p.onPlay ? <PlayButton label={`Play ${p.title}`} onPlay={p.onPlay} /> : null}
    </div>
  );
}

/** The round play button centered over a card's art, which its layer spans. */
export function PlayButton({ label, onPlay }: { label: string; onPlay: () => void }) {
  return (
    <div className="play-layer">
      <button className="tile-play" aria-label={label} title={label} onClick={onPlay}>
        <Svg svg={Play} size={18} />
      </button>
    </div>
  );
}

/** Plays a request, or what a title's Play plays; `alone`, as Search plays, lets nothing follow it. */
export function usePlay(alone?: boolean) {
  const model = useModel();
  const nav = useNav();
  const request = (r: PlayRequest) => nav.push("player", playParams(r, alone));
  return {
    request,
    title: (item: Pick<Item, "id" | "kind">) => () => {
      titlePlay(model.viewer, item)
        .then((r) => r && request(r))
        .catch((e) => model.fail("play.title", e, "Couldn’t play it."));
    },
  };
}

/** Opens a title's page: a season's own, else its details. */
export function useOpen() {
  const nav = useNav();
  return (item: Pick<Item, "id" | "kind">) =>
    nav.push(item.kind === "season" ? "season" : "detail", { id: item.id });
}

/** What load reads, read again by reload; failed once a read fails, reported under context. */
export function useLoad<T>(context: string, load: () => Promise<T>) {
  const model = useModel();
  const [value, setValue] = useState<T>();
  const [failed, setFailed] = useState(false);
  const run = useRef(load);
  useEffect(() => {
    run.current = load;
  });
  const reload = useCallback(() => {
    let live = true;
    run
      .current()
      .then((v) => {
        if (!live) return;
        setValue(v);
        setFailed(false);
      })
      .catch((e) => {
        if (!live) return;
        model.fail(context, e);
        setFailed(true);
      });
    return () => {
      live = false;
    };
  }, [model, context]);
  return { value, failed, reload };
}

export function Message({ text, retry }: { text: string; retry?: () => void }) {
  return (
    <div className="message">
      <p>{text}</p>
      {retry ? <button onClick={retry}>Try again</button> : null}
    </div>
  );
}
