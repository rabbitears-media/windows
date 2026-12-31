// One title's page, read from the server: the item, its parents, a show's
// seasons and progress or a season's episodes with their watch states, and a
// movie's or episode's files, neighbors and collection.
import { ok, type Schemas } from "@rabbit-ears/core";
import {
  inProgress,
  title as itemTitle,
  playTarget,
  seasonStep,
  showProgress,
  watchState,
  watchStates,
  type Item,
  type ViewerCtx,
  type WatchState,
} from "@rabbit-ears/core/data";
import { preselect } from "@rabbit-ears/core/editions";
import {
  airDate,
  episodeSub,
  formatParts,
  join,
  left,
  runtime,
  seasonSub,
  spokenLanguage,
  subtitles,
} from "@rabbit-ears/core/format";
import { mbps, resolutionLabel } from "@rabbit-ears/core/quality";
import { containerStep, countsOf, markWatched, type WatchStep } from "@rabbit-ears/core/watched";
import { showStep, stepOf, yearOf } from "./home";
import type { Change } from "./model";
import { episodeCount, episodesIn, seasonEpisodes, showProgressOf, showSeasons } from "./play-key";

export interface Detail {
  item: Item;
  /** A season's or episode's show, for the eyebrow. */
  show?: Item;
  /** An episode's season. */
  season?: Item;
  /** A show's seasons, specials last. */
  seasons: Item[];
  /**
   * A season's episodes in play order; a show's, from its progress, only the
   * first of each season whose tile, runtime or Play needs it, else every one.
   */
  episodes: Item[];
  /** The watch states of the item and its episodes; a show's, from its progress, only of what Play plays. */
  states: Map<string, WatchState>;
  /** A show's progress, with each season's; none from a server without one show's. */
  progress?: Schemas["ShowProgress"];
  /** What a show's or season's Play plays: the episode core's playTarget picks over all of them. */
  target?: { episode: Item; resume: boolean };
  /** A movie's collections and neighbors, an episode's neighbors; none when the server could not say. */
  related?: Schemas["ItemRelated"];
  /** The watch step of each related title, by id; none when the server could not say. */
  steps?: Map<string, WatchStep>;
  /** A movie's or episode's files; none when the server could not say. */
  files: MediaFile[];
}

export type MediaFile = Schemas["MediaFile"];
export type Track = Schemas["Track"];

const getItem = (ctx: ViewerCtx, itemId: string) =>
  ok(ctx.api.GET("/items/{itemId}", { params: { path: { itemId } } }));

type Report = (context: string, e: unknown) => void;

/** What relates is extra to the page: a read that fails is reported and left out. */
const related = (ctx: ViewerCtx, itemId: string, report: Report) =>
  ok(ctx.api.GET("/items/{itemId}/related", { params: { path: { itemId } } })).catch((e) => {
    report("detail.related", e);
    return undefined;
  });

/** Every title the related answer offers: the collections' items, then Next and Previous. */
const relatedItems = (r: Schemas["ItemRelated"] | undefined) =>
  r
    ? [...(r.collections ?? []).flatMap((c) => c.items), r.next, r.previous].filter(
        (i): i is Item => !!i,
      )
    : [];

/** The steps of the related titles, from one read of the profile's states; a read that fails is reported and left out. */
async function relatedSteps(
  ctx: ViewerCtx,
  rel: Schemas["ItemRelated"] | undefined,
  report: Report,
) {
  const items = relatedItems(rel);
  if (!items.length) return undefined;
  try {
    const [ws, progress] = await Promise.all([
      items.some((i) => i.kind !== "show") ? watchStates(ctx) : undefined,
      items.some((i) => i.kind === "show") ? showProgress(ctx) : undefined,
    ]);
    return new Map(
      items.map((i) => [
        i.id,
        i.kind === "show"
          ? showStep(progress?.get(i.id))
          : stepOf(ws?.get(i.id), i.metadata?.runtimeMinutes),
      ]),
    );
  } catch (e) {
    report("detail.steps", e);
    return undefined;
  }
}

const one = (w: WatchState | undefined) => new Map(w ? [[w.itemId, w]] : []);

/** The files are extra to the page too. */
const files = (ctx: ViewerCtx, itemId: string, report: Report) =>
  ok(ctx.api.GET("/media-files", { params: { query: { itemId } } })).then(
    (p) => p.items,
    (e) => {
      report("detail.files", e);
      return [];
    },
  );

/** The page of title id; its related titles and files, when they can't be read, are reported and left out. */
export async function loadDetail(ctx: ViewerCtx, id: string, report: Report): Promise<Detail> {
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
      const [seasons, progress] = await Promise.all([
        showSeasons(ctx, id),
        showProgressOf(ctx, id),
      ]);
      if (!progress) {
        const [episodes, states] = await Promise.all([
          episodesIn(ctx, seasons),
          watchStates(ctx, id),
        ]);
        return {
          ...base,
          seasons,
          episodes,
          states,
          target: playTarget(episodes, states, seasons),
        };
      }
      const next = progress.nextEpisodeId;
      const opening = seasons.find((s) => episodeCount(progress, s.id) > 0);
      // A season's first episode dates its tile when it has no year and gives its
      // runtime when neither it nor the show has one; the first season's is also Play with no next.
      const needed = seasons.filter(
        (s) =>
          episodeCount(progress, s.id) > 0 &&
          (!/^\d{4}/.test(s.metadata?.releaseDate ?? "") ||
            (s === opening && !next) ||
            (s.metadata?.runtimeMinutes == null && item.metadata?.runtimeMinutes == null)),
      );
      const [firsts, episode, state] = await Promise.all([
        Promise.all(needed.map((s) => seasonEpisodes(ctx, s.id).then((e) => e[0]))),
        next ? getItem(ctx, next) : undefined,
        next ? watchState(ctx, next) : undefined,
      ]);
      const episodes = firsts.filter((e) => e !== undefined);
      // No next one, as with every episode watched: the first plays from the start.
      const target = episode
        ? { episode, resume: inProgress(state) }
        : episodes[0] && { episode: episodes[0], resume: false };
      return { ...base, seasons, episodes, states: one(state), progress, target };
    }
    case "season": {
      const [episodes, states, show] = await Promise.all([
        seasonEpisodes(ctx, id),
        watchStates(ctx, id),
        item.parentId ? getItem(ctx, item.parentId) : undefined,
      ]);
      return { ...base, episodes, states, show, target: playTarget(episodes, states, [item]) };
    }
    case "episode": {
      const [state, season, show, rel, fs] = await Promise.all([
        watchState(ctx, id),
        item.parentId ? getItem(ctx, item.parentId) : undefined,
        item.showId ? getItem(ctx, item.showId) : undefined,
        related(ctx, id, report),
        files(ctx, id, report),
      ]);
      const steps = await relatedSteps(ctx, rel, report);
      return { ...base, states: one(state), season, show, related: rel, steps, files: fs };
    }
    default: {
      const [state, rel, fs] = await Promise.all([
        watchState(ctx, id),
        related(ctx, id, report),
        files(ctx, id, report),
      ]);
      const steps = await relatedSteps(ctx, rel, report);
      return { ...base, states: one(state), related: rel, steps, files: fs };
    }
  }
}

/** The page's watch step: a movie's or episode's own, a show's or season's over its episodes. */
export function detailStep(d: Detail): WatchStep {
  if (d.progress) return showStep(d.progress);
  return d.item.kind === "show" || d.item.kind === "season"
    ? containerStep(countsOf(d.episodes, d.states))
    : stepOf(d.states.get(d.item.id), d.item.metadata?.runtimeMinutes);
}

/** A show's season as its tile draws it: its episode count, its first episode when read, its watch step and its line. */
export function seasonTile(d: Detail, s: Item) {
  const eps = d.episodes.filter((e) => e.parentId === s.id);
  const first = eps[0];
  const count = d.progress ? episodeCount(d.progress, s.id) : eps.length;
  // The runtime is the season's, else the show's, else its first episode's.
  const typical = d.item.metadata?.runtimeMinutes ?? first?.metadata?.runtimeMinutes;
  return {
    count,
    first,
    step: d.progress ? seasonStep(d.progress, s.id) : containerStep(countsOf(eps, d.states)),
    line: seasonSub(s, count, typical, first),
  };
}

const lists = (d: Detail, id: string) =>
  [d.item, d.show, d.season, ...d.episodes, ...relatedItems(d.related)].some((i) => i?.id === id);

/**
 * Whether change may be any show's on the page: a show's page from its
 * progress lists few episodes, so one named without its show may be its own.
 */
export const anyShow = (d: Detail, change: Change) =>
  !!d.progress && !change.showId && !lists(d, change.id);

/** Whether the page shows what change names: its title, an episode it lists, a related title, its show or season, or of a show any episode. */
export const shows = (d: Detail, change: Change) =>
  change.showId === d.item.id || lists(d, change.id) || anyShow(d, change);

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

/** The rating a movie has, which a show's seasons and episodes take from it. */
export const ratingOf = (i: Item, show?: Item) =>
  (i.kind === "movie" ? i : (show ?? i))?.metadata?.contentRating || undefined;

/** A movie's or episode's header; an episode's eyebrow names its show and season. */
export function playableHeading(d: Detail): { eyebrow?: Item[]; title: string; facts: string } {
  const { item } = d;
  const minutes = item.metadata?.runtimeMinutes;
  return item.kind === "episode"
    ? {
        eyebrow: [d.show, d.season].filter((x): x is Item => !!x),
        title: episodeHeading(item),
        facts: join(runtime(minutes), airDate(item.metadata?.releaseDate)),
      }
    : { title: withYear(item), facts: join(runtime(minutes), genres(item)) };
}

/** The line under a related title's tile. */
export const relatedLine = (i: Item) =>
  i.kind === "episode" ? episodeSub(i) : join(runtime(i.metadata?.runtimeMinutes), yearOf(i));

/** Next, then Previous, each only when there is one, with its heading. */
export function neighbors(d: Detail) {
  const episode = d.item.kind === "episode";
  return [
    d.related?.next && { heading: `Next ${episode ? "episode" : "film"}`, item: d.related.next },
    d.related?.previous && {
      heading: `Previous ${episode ? "episode" : "film"}`,
      item: d.related.previous,
    },
  ].filter((x): x is { heading: string; item: Item } => !!x);
}

/** An episode row's line, with what is left of it in progress. */
export function episodeLine(e: Item, w: WatchState | undefined) {
  const minutes = e.metadata?.runtimeMinutes;
  return join(episodeSub(e), w && minutes && inProgress(w) && left(minutes, w.positionMs));
}

/** The file Play uses: the first copy on disk of the edition chosen, else the preselected one; else the largest file. */
export function playFile(
  d: Pick<Detail, "item" | "files" | "states">,
  editionId?: string,
): MediaFile | undefined {
  const eds = d.item.editions ?? [];
  const edition =
    eds.find((e) => e.id === editionId) ??
    (eds.length ? preselect(eds, d.states.get(d.item.id)) : undefined);
  const copy = edition?.copies.find((c) => !c.unavailable)?.mediaFileId;
  return (
    d.files.find((f) => f.id === copy) ?? [...d.files].sort((a, b) => b.sizeBytes - a.sizeBytes)[0]
  );
}

/**
 * The audio tracks of the file Play uses that a play may pick from, none unless it has two or
 * more; the one the page names, picked or else the file's default; and the pick a play sends, none
 * for a track of another file.
 */
export function audioPick(f: MediaFile | undefined, picked?: string) {
  const tracks = f?.tracks.filter((t) => t.kind === "audio") ?? [];
  const pick = tracks.find((t) => t.id === picked);
  return {
    tracks: tracks.length > 1 ? tracks : [],
    shown: pick ?? tracks.find((t) => t.isDefault) ?? tracks[0],
    audioTrackId: pick?.id,
  };
}

const CHANNELS: Record<number, string> = { 1: "Mono", 2: "Stereo", 6: "5.1", 8: "7.1" };

/** `English · 5.1`; a track with no language shows only its sound. */
export function audioLabel(t: Track): string {
  const sound = t.channels ? (CHANNELS[t.channels] ?? `${t.channels} ch`) : t.codec.toUpperCase();
  const lang = spokenLanguage(t.language);
  return lang ? `${lang} · ${sound}` : sound;
}

/** `English SDH`: the track's title alone when it names the language, as the Details page says it. */
export const subtitleLabel = (t: Track): string => subtitles([t]);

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
  // By the value as printed, so one that rounds up to 1000.0 moves to the next unit.
  for (; Number(n.toFixed(1)) >= 1000 && i < units.length - 1; i++) n /= 1000;
  return i === 0 ? `${bytes} B` : `${n.toFixed(1)} ${units[i]}`;
}
