// The pieces the desktop pages share: icons, server art, the watch mark and
// progress bar, title cards, and playing or opening a title.
import { stepLabel, type WatchStep } from "@rabbit-ears/core/watched";
import { Play } from "lucide-static";
import { useEffect, type CSSProperties, type RefObject } from "react";
import { Art } from "../shared/ui/image";
import { opener, usePlayOn } from "../shared/ui/play";
import { WatchMark as Mark } from "../shared/ui/watch-mark";
import { useNav } from "./nav";

/** Takes focus into `into`, if given, as it mounts, and gives it back to where it was as it unmounts. */
export function useFocusReturn(into?: RefObject<HTMLElement | null>) {
  useEffect(() => {
    const before = document.activeElement;
    into?.current?.focus();
    return () => {
      if (before instanceof HTMLElement && before.isConnected) before.focus();
    };
  }, [into]);
}

export function Svg({ svg, size = 18 }: { svg: string; size?: number }) {
  const sized = svg
    .replace(/width="24"/, `width="${size}"`)
    .replace(/height="24"/, `height="${size}"`);
  return <span className="svg" aria-hidden dangerouslySetInnerHTML={{ __html: sized }} />;
}

/** The watched mark, in the desktop's stroke. */
export const WatchMark = ({ step, size }: { step: WatchStep; size: number }) => (
  <Mark step={step} size={size} stroke={2.5} />
);

/** The corner mark of how much is watched; none once watched or for what has no state. */
export function WatchDot({ step }: { step?: WatchStep }) {
  if (step === undefined || step >= 100) return null;
  return (
    <span className="watch-dot" role="img" aria-label={stepLabel(step)}>
      <WatchMark step={step} size={12} />
    </span>
  );
}

export function Bar({ value }: { value?: number }) {
  if (!value) return null;
  return (
    <div
      className="bar"
      role="img"
      aria-label={`${Math.round(Math.min(1, value) * 100)} percent watched`}
    >
      <div style={{ width: `${Math.min(1, value) * 100}%` }} />
    </div>
  );
}

export { Art };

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
      <button className="tile-open" onClick={p.onOpen}>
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
export const usePlay = (alone?: boolean) => usePlayOn(useNav(), "play.title", alone);

/** Opens a title's details. */
export const useOpen = () => opener(useNav());

/** An error line, announced as it appears; mounted always, as a screen reader needs, and hidden while there is none. */
export function ErrorLine({ message, as: Tag = "p" }: { message?: string; as?: "p" | "small" }) {
  return (
    <Tag className="error" role="alert" hidden={!message}>
      {message}
    </Tag>
  );
}

export function Message({ text, retry }: { text: string; retry?: () => void }) {
  return (
    <div className="message">
      <p>{text}</p>
      {retry ? <button onClick={retry}>Try again</button> : null}
    </div>
  );
}
