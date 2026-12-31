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
import type { WatchStep } from "@rabbit-ears/core/watched";
import { WatchMark as Mark } from "../shared/ui/watch-mark";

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

/** The watched mark, in the Xbox's stroke. */
export const WatchMark = ({ step, size }: { step: WatchStep; size: number }) => (
  <Mark step={step} size={size} stroke={2} />
);
