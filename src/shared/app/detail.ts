// One title's page, read from the server: the item, its parents, a show's
// seasons or a season's episodes with their watch states, and a movie's or
// episode's files, neighbors and collection.
import { ok, type Schemas } from "@rabbit-ears/core";
import {
  title as itemTitle,
  watchState,
  watchStates,
  type Item,
  type ViewerCtx,
  type WatchState,
} from "@rabbit-ears/core/data";
import { defaultEdition } from "@rabbit-ears/core/editions";
import { formatParts, join, language } from "@rabbit-ears/core/format";
import { mbps, resolutionLabel } from "@rabbit-ears/core/quality";
import { containerStep, countsOf, markWatched, type WatchStep } from "@rabbit-ears/core/watched";
import { stepOf } from "./home";
import { yearOf } from "./library";
import { seasonEpisodes, showEpisodes } from "./play-key";

export interface Detail {
  item: Item;
  /** A season's or episode's show, for the eyebrow. */
  show?: Item;
  /** An episode's season. */
  season?: Item;
  /** A show's seasons, specials last. */
  seasons: Item[];
  /** Every episode under a show or season, in play order. */
  episodes: Item[];
  /** The watch states of the item and every episode under it. */
  states: Map<string, WatchState>;
  /** A movie's collections and neighbors, an episode's neighbors; none when the server could not say. */
  related?: Schemas["ItemRelated"];
  /** A movie's or episode's files; none when the server could not say. */
  files: MediaFile[];
}

export type MediaFile = Schemas["MediaFile"];
export type Track = Schemas["Track"];

const getItem = (ctx: ViewerCtx, itemId: string) =>
  ok(ctx.api.GET("/items/{itemId}", { params: { path: { itemId } } }));

/** What relates is extra to the page: a read that fails leaves it out. */
const related = (ctx: ViewerCtx, itemId: string) =>
  ok(ctx.api.GET("/items/{itemId}/related", { params: { path: { itemId } } })).catch(
    () => undefined,
  );

const one = (w: WatchState | undefined) => new Map(w ? [[w.itemId, w]] : []);

/** The files are extra to the page too. */
const files = (ctx: ViewerCtx, itemId: string) =>
  ok(ctx.api.GET("/media-files", { params: { query: { itemId } } })).then(
    (p) => p.items,
    () => [],
  );

export async function loadDetail(ctx: ViewerCtx, id: string): Promise<Detail> {
  const item = await getItem(ctx, id);
  const base = {
    item,
    seasons: [],
    episodes: [],
    files: [],
    states: new Map<string, WatchState>(),
  };
  switch (item.kind) {
    case "show": {
      const [{ seasons, episodes }, states] = await Promise.all([
        showEpisodes(ctx, id),
        watchStates(ctx, id),
      ]);
      return { ...base, seasons, episodes, states };
    }
    case "season": {
      const [episodes, states, show] = await Promise.all([
        seasonEpisodes(ctx, id),
        watchStates(ctx, id),
        item.parentId ? getItem(ctx, item.parentId) : undefined,
      ]);
      return { ...base, episodes, states, show };
    }
    case "episode": {
      const [state, season, show, rel, fs] = await Promise.all([
        watchState(ctx, id),
        item.parentId ? getItem(ctx, item.parentId) : undefined,
        item.showId ? getItem(ctx, item.showId) : undefined,
        related(ctx, id),
        files(ctx, id),
      ]);
      return { ...base, states: one(state), season, show, related: rel, files: fs };
    }
    default: {
      const [state, rel, fs] = await Promise.all([
        watchState(ctx, id),
        related(ctx, id),
        files(ctx, id),
      ]);
      return { ...base, states: one(state), related: rel, files: fs };
    }
  }
}

/** The page's watch step: a movie's or episode's own, a show's or season's over its episodes. */
export function detailStep(d: Detail): WatchStep {
  return d.item.kind === "show" || d.item.kind === "season"
    ? containerStep(countsOf(d.episodes, d.states))
    : stepOf(d.states.get(d.item.id));
}

/** Marks the title watched when it is not all watched, else unwatched; a show or season marks its episodes. */
export const toggleWatched = (ctx: ViewerCtx, d: Detail) =>
  markWatched(ctx, [d.item.id], detailStep(d) < 100);

/** `Season 2`; a season without a number (Specials) keeps its own name. */
export const seasonTitle = (s: Item) =>
  s.seasonNumber && s.seasonNumber > 0 ? `Season ${s.seasonNumber}` : itemTitle(s);

/** `Title (2021)`, the year left out when unknown. */
export const withYear = (i: Item, year = yearOf(i)) => `${itemTitle(i)}${year ? ` (${year})` : ""}`;

/** `5. Title`. */
export const episodeHeading = (e: Item) =>
  [e.episodeNumber ? `${e.episodeNumber}.` : undefined, itemTitle(e)].filter(Boolean).join(" ");

export const genres = (i: Item) => i.genres?.map((g) => g.name).join(", ");

/** The file Play uses: the default edition's first copy on disk, else the largest. */
export function playFile(d: Pick<Detail, "item" | "files">): MediaFile | undefined {
  const eds = d.item.editions ?? [];
  const copy = eds.length
    ? defaultEdition(eds).copies.find((c) => !c.unavailable)?.mediaFileId
    : undefined;
  return (
    d.files.find((f) => f.id === copy) ?? [...d.files].sort((a, b) => b.sizeBytes - a.sizeBytes)[0]
  );
}

const CHANNELS: Record<number, string> = { 1: "Mono", 2: "Stereo", 6: "5.1", 8: "7.1" };

/** `English · 5.1`; a track with no language shows only its sound. */
export function audioLabel(t: Track): string {
  const sound = t.channels ? (CHANNELS[t.channels] ?? `${t.channels} ch`) : t.codec.toUpperCase();
  return /^(und)?([-_]|$)/i.test(t.language ?? "") ? sound : `${language(t.language)} · ${sound}`;
}

/** `4K HDR10 · HEVC · 38 Mb/s`: what the Video row says of a file; none without a video track. */
export function videoLine(f: MediaFile): string | undefined {
  const video = f.tracks.find((t) => t.kind === "video");
  if (!video) return undefined;
  const hdr = formatParts([video]).find((p) => p.icon === "sun")?.text;
  return join(
    [resolutionLabel(video.width ?? 0, video.height ?? 0), hdr].filter(Boolean).join(" "),
    video.codec.toUpperCase(),
    f.bitrate && mbps(f.bitrate),
  );
}

/** Decimal units to one place: `110.6 MB`. */
export function fileSize(bytes: number): string {
  const units = ["B", "KB", "MB", "GB", "TB"];
  let n = bytes;
  let i = 0;
  for (; n >= 1000 && i < units.length - 1; i++) n /= 1000;
  return i === 0 ? `${bytes} B` : `${n.toFixed(1)} ${units[i]}`;
}
