// Lucide icons, drawn from lucide-static's SVG text at the pinned version, and
// the watched mark every client draws.
import {
  ChevronLeft,
  Film,
  House,
  Info,
  Pause,
  Play,
  RotateCcw,
  Search,
  Server,
  Tv,
  UserRound,
} from "lucide-static";
import { ArrowUpDown, Check, ChevronDown } from "lucide-static";
import { Captions } from "lucide-static";
import { Monitor, Sun, Volume2 } from "lucide-static";
import { titleStep, type WatchStep } from "@rabbit-ears/core/watched";

const ICONS = {
  "chevron-left": ChevronLeft,
  film: Film,
  house: House,
  info: Info,
  pause: Pause,
  play: Play,
  "rotate-ccw": RotateCcw,
  search: Search,
  server: Server,
  tv: Tv,
  "user-round": UserRound,
  "arrow-up-down": ArrowUpDown,
  check: Check,
  "chevron-down": ChevronDown,
  captions: Captions,
  monitor: Monitor,
  sun: Sun,
  "volume-2": Volume2,
};

export type IconName = keyof typeof ICONS;

export function Icon({ name, size = 36 }: { name: IconName; size?: number }) {
  const svg = ICONS[name]
    .replace(/width="24"/, `width="${size}"`)
    .replace(/height="24"/, `height="${size}"`);
  return <span className="icon" aria-hidden dangerouslySetInnerHTML={{ __html: svg }} />;
}

/**
 * The watched mark: a full dot unwatched, a ring with a filled wedge of what
 * is left partly, the ring alone watched, as the core package's watchIcon names.
 */
export function WatchMark({ step, size = 30 }: { step: WatchStep; size?: number }) {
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
        strokeWidth="2"
      />
      {wedge && <path d={wedge} fill="currentColor" />}
    </svg>
  );
}

export { titleStep };
