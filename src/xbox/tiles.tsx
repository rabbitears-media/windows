// Tiles of the browse screens: art with the watch mark and progress bar over
// it, then its title and line. The media remote's Play key plays the focused
// tile, as its detail page's Play or Resume would; A opens it.
import {
  doesFocusableExist,
  getCurrentFocusKey,
  setFocus,
} from "@noriginmedia/norigin-spatial-navigation";
import type { Item } from "@rabbit-ears/core/data";
import type { WatchStep } from "@rabbit-ears/core/watched";
import {
  createContext,
  useContext,
  useEffect,
  useId,
  useRef,
  useState,
  type ReactNode,
  type RefObject,
} from "react";
import { playParams, titlePlay, type PlayRequest } from "../shared/app/play-key";
import { useImage } from "../shared/ui/image";
import { isGroup, useFocusRef } from "./focus";
import { WatchMark } from "./icon";
import { useModel } from "./model-context";
import { useCommand, useNav } from "./nav";

export type Shape = "poster" | "wide";

type Target = { key: string; run: () => void };
const PlayKeyContext = createContext<RefObject<Target | undefined> | undefined>(undefined);

/**
 * Where the Play key plays the focused tile within. `fallback` takes the key
 * when no tile of the scope holds focus, as a detail page plays its own title.
 */
export function PlayKeyScope({
  children,
  fallback,
}: {
  children: ReactNode;
  fallback?: () => void;
}) {
  const target = useRef<Target | undefined>(undefined);
  useCommand("play", () => {
    const t = target.current;
    if (t && getCurrentFocusKey() === t.key) return t.run();
    if (fallback) return fallback();
    return false;
  });
  return <PlayKeyContext.Provider value={target}>{children}</PlayKeyContext.Provider>;
}

/** A focus key of the calling control and its onFocus, which makes run what the Play key does while it holds focus. */
export function usePlayKey(run?: () => void): { focusKey: string; onFocus: () => void } {
  const scopeRef = useContext(PlayKeyContext);
  const focusKey = useId();
  return {
    focusKey,
    onFocus: () => {
      if (scopeRef) scopeRef.current = run ? { key: focusKey, run } : undefined;
    },
  };
}

/** The corner mark of how much is watched, in the accent; none once watched or for what has no state. */
export function WatchDot({ step }: { step?: WatchStep }) {
  if (step === undefined || step >= 100) return null;
  return (
    <span className="watch-dot">
      <WatchMark step={step} size={28} />
    </span>
  );
}

export function Bar({ value }: { value?: number }) {
  if (!value) return null;
  return (
    <div className="track">
      <div className="progress" style={{ width: `${value * 100}%` }} />
    </div>
  );
}

/** A server image filling its box, read once the box comes near the screen. */
export function Art({ path, className }: { path?: string; className?: string }) {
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
    <div ref={box} className={"art" + (className ? ` ${className}` : "")}>
      {src && <img src={src} alt="" />}
    </div>
  );
}

export interface TileProps {
  title: string;
  line?: string;
  /** Server-relative. */
  art?: string;
  shape?: Shape;
  step?: WatchStep;
  progress?: number;
  onPress: () => void;
  /** What the Play key does while it holds focus. */
  onPlayKey?: () => void;
  autoFocus?: boolean;
  /** Takes focus when nothing holds it, as at launch. */
  first?: boolean;
  /** The tile's width in pixels, for a grid that fills its row; else the shape's own. */
  width?: number;
}

export function Tile(p: TileProps) {
  const play = usePlayKey(p.onPlayKey);
  const { ref, focused } = useFocusRef({
    focusKey: play.focusKey,
    onPress: p.onPress,
    onFocus: play.onFocus,
    autoFocus: p.autoFocus,
  });
  useFirstFocus(p.first ? play.focusKey : undefined);
  const shape = p.shape ?? "poster";
  const progress = p.progress && (p.step ?? 0) < 100 ? p.progress : 0;
  const width = p.width ? { width: p.width } : undefined;
  return (
    <div
      ref={ref}
      role="button"
      aria-label={p.title}
      className={`tile tile-${shape}` + (focused ? " focused" : "")}
      style={width}
      onClick={p.onPress}
    >
      <div
        className="tile-art"
        style={p.width ? { width: p.width, height: p.width * ASPECT[shape] } : undefined}
      >
        <Art path={p.art} />
        <WatchDot step={p.step} />
        <Bar value={progress} />
      </div>
      <div className="tile-title">{p.title}</div>
      {p.line ? <div className="tile-line">{p.line}</div> : null}
    </div>
  );
}

const ASPECT: Record<Shape, number> = { poster: 1.5, wide: 9 / 16 };

/** Focuses key once, when no control holds focus, as at launch; a tab's screen never takes it from the tab bar. */
export function useFirstFocus(key: string | undefined) {
  useEffect(() => {
    if (!key) return;
    // The key of a screen taken down, as Who's watching, may linger as the current one.
    const current = getCurrentFocusKey();
    if (!current || current === "SN:ROOT" || !doesFocusableExist(current) || isGroup(current))
      setFocus(key);
  }, [key]);
}

/**
 * Runs fn each time the tab's screen shows again under the pushed screens,
 * which hide it while they are open, so what it shows is brought up to date
 * and the focus it held is given back.
 */
export function useShownAgain(fn: () => void, ready?: string | false) {
  const anchor = useRef<HTMLDivElement>(null);
  const run = useRef(fn);
  const marker = useRef(ready);
  useEffect(() => {
    run.current = fn;
    marker.current = ready;
  });
  useEffect(() => {
    const host = anchor.current?.closest(".tab-content")?.parentElement;
    if (!host) return;
    let hidden = host.style.display === "none";
    const watch = new MutationObserver(() => {
      const now = host.style.display === "none";
      if (hidden && !now) {
        // The closed screen took `data-ready` with it; the tab's own marker did not change.
        if (marker.current) document.documentElement.dataset.ready = marker.current;
        run.current();
      }
      hidden = now;
    });
    watch.observe(host, { attributes: true, attributeFilter: ["style"] });
    return () => watch.disconnect();
  }, []);
  return anchor;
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
        .catch((e) => model.fail("play.key", e, "Couldn’t play it."));
    },
  };
}

/** Opens a title's page: a season's own, else its details. */
export function useOpen() {
  const nav = useNav();
  return (item: Pick<Item, "id" | "kind">) =>
    nav.push(item.kind === "season" ? "season" : "detail", { id: item.id });
}
