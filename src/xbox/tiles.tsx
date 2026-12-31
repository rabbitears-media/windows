// Tiles of the browse screens: art with the watch mark and progress bar over
// it, then its title and line. The media remote's Play key plays the focused
// tile, as its detail page's Play or Resume would; A opens it.
import {
  doesFocusableExist,
  getCurrentFocusKey,
  setFocus,
} from "@noriginmedia/norigin-spatial-navigation";
import { TRY_AGAIN } from "@rabbit-ears/core/copy";
import { stepLabel, type WatchStep } from "@rabbit-ears/core/watched";
import {
  createContext,
  useContext,
  useEffect,
  useId,
  useRef,
  type ReactNode,
  type RefObject,
} from "react";
import { Art } from "../shared/ui/image";
import { opener, usePlayOn } from "../shared/ui/play";
import { Button, FocusGroup, isGroup, useFocusRef } from "./focus";
import { WatchMark } from "./icon";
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
export function usePlayKey(
  run?: () => void,
  key?: string,
): { focusKey: string; onFocus: () => void } {
  const scopeRef = useContext(PlayKeyContext);
  const id = useId();
  const focusKey = key ?? id;
  // The control keeps focus while it draws another title, which the Play key then plays.
  const latest = useRef(run);
  useEffect(() => {
    latest.current = run;
  });
  return {
    focusKey,
    onFocus: () => {
      if (scopeRef)
        scopeRef.current = run ? { key: focusKey, run: () => latest.current?.() } : undefined;
    },
  };
}

/** A control's name: its parts in reading order. */
export const spoken = (...parts: (string | undefined)[]) =>
  parts.filter((s) => s?.trim()).join(", ");

/** What the corner mark shows, aloud; nothing once watched or for what has no state. */
export const watchSpoken = (step: WatchStep | undefined) =>
  step !== undefined && step < 100 ? stepLabel(step) : undefined;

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

export { Art };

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
  /** Takes focus when nothing holds it, as at launch. */
  first?: boolean;
  /** The tile's width in pixels, for a grid that fills its row; else the shape's own. */
  width?: number;
  /** A key the screen can focus the tile by; else one of its own. */
  focusKey?: string;
}

export function Tile(p: TileProps) {
  const play = usePlayKey(p.onPlayKey, p.focusKey);
  const { ref, focused } = useFocusRef({
    focusKey: play.focusKey,
    onPress: p.onPress,
    onFocus: play.onFocus,
  });
  useFirstFocus(p.first ? play.focusKey : undefined);
  const shape = p.shape ?? "poster";
  const progress = p.progress && (p.step ?? 0) < 100 ? p.progress : 0;
  const width = p.width ? { width: p.width } : undefined;
  return (
    <div
      ref={ref}
      tabIndex={-1}
      role="button"
      aria-label={spoken(p.title, p.line, watchSpoken(p.step))}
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

/** Plays a request, or what a title's Play plays; `alone`, as Search plays, lets nothing follow it. */
export const usePlay = (alone?: boolean) => usePlayOn(useNav(), "play.key", alone);

/** Opens a title's details. */
export const useOpen = () => opener(useNav());

/** What a screen says when its read failed, and Try again. */
export function Failed({
  text,
  retry,
  autoFocus,
}: {
  text: string;
  retry: () => void;
  autoFocus?: boolean;
}) {
  return (
    <>
      <div className="message">{text}</div>
      <FocusGroup className="message-row" autoFocus={autoFocus}>
        <Button title={TRY_AGAIN} onPress={retry} />
      </FocusGroup>
    </>
  );
}
