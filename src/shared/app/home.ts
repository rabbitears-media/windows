// Home's rows as the server decides them for the profile, read fresh on each
// visit. Of the entries, the titles show: the YouTube videos, stations and
// Watch Together rows this client does not yet play, and an item of a kind a
// newer server adds, are left out.
import { ok, type Schemas } from "@rabbit-ears/core";
import { artKey } from "@rabbit-ears/core/artwork";
import { CONTINUE_WATCHING, NEXT_UP } from "@rabbit-ears/core/copy";
import {
  epCode,
  epTitle,
  resumeFraction,
  title,
  today as localDay,
  type ViewerCtx,
} from "@rabbit-ears/core/data";
import { episodeSubOut, join, left, runtime, showSub } from "@rabbit-ears/core/format";
import { placeIn } from "@rabbit-ears/core/progress";
import { containerStep, titleStep, type WatchStep } from "@rabbit-ears/core/watched";
import { savedEdition, type PlayRequest } from "./play-key";

export type HomeRow = Schemas["HomeRow"];
export type HomeEntry = Schemas["HomeEntry"];
type Kind = Schemas["HomeRowKind"];

/** The rows of titles; on_now holds stations and new_videos YouTube videos. */
const SHOWN: Kind[] = ["continue_watching", "next_up", "occasion", "recently_added"];

/** The item kinds a tile and its detail page handle. */
const KINDS: Schemas["Item"]["kind"][] = ["movie", "show", "season", "episode"];

const rowLabel = (kind: Kind): string =>
  ({
    continue_watching: CONTINUE_WATCHING,
    next_up: NEXT_UP,
    on_now: "On now",
    occasion: "Occasions",
    recently_added: "Recently added",
    new_videos: "New from your channels",
  })[kind];

export const rowName = (row: HomeRow): string =>
  row.kind === "occasion" && row.occasion
    ? row.occasion.headline || row.occasion.name
    : rowLabel(row.kind);

/** The profile's Home rows for today, each holding only titles; a row left empty is dropped. */
export async function loadHome(ctx: ViewerCtx, today: () => string = localDay): Promise<HomeRow[]> {
  const home = await ok(
    ctx.api.GET("/profiles/{profileId}/home", {
      params: { path: { profileId: ctx.profile.id }, query: { date: today() } },
    }),
  );
  return home.rows
    .filter((r) => SHOWN.includes(r.kind))
    .map((r) => ({ ...r, entries: r.entries.filter((e) => e.item && KINDS.includes(e.item.kind)) }))
    .filter((r) => r.entries.length > 0);
}

/** A watch state's step, of the title's runtime when the server sends none; a title with none is unwatched. */
export const stepOf = (w: Schemas["WatchState"] | undefined, minutes?: number): WatchStep =>
  w ? (w.watchStep ?? titleStep(w.watched, w.positionMs, minutes && minutes * 60000)) : 0;

/** A show's step by its progress; a show the progress omits, as a kid's an adult hides, is 100, unmarked. */
export const showStep = (p: Schemas["ShowProgress"] | undefined): WatchStep =>
  p
    ? (p.watchStep ??
      containerStep({
        total: p.episodes,
        watched: p.episodes - p.unwatched,
        started: p.inProgress,
      }))
    : 100;

/** A season or an episode out of its show is named by its show. */
export const entryTitle = (e: HomeEntry): string =>
  e.item
    ? ((e.item.kind === "episode" || e.item.kind === "season" ? e.item.showTitle : undefined) ??
      title(e.item))
    : "";

/** A tile's title: an episode's own, with its show in the line under it; else as entryTitle. */
export const tileTitle = (e: HomeEntry): string =>
  e.item?.kind === "episode" ? title(e.item) : entryTitle(e);

/** The watch step of an entry's tile. */
export function entryStep(e: HomeEntry): WatchStep | undefined {
  if (e.item?.kind === "show") return showStep(e.showProgress);
  if (e.item?.kind === "movie" || e.item?.kind === "episode")
    return stepOf(e.watchState, e.item.metadata?.runtimeMinutes);
  return undefined;
}

/** The playlist or collection an entry is the current row of, with its progress. */
const containerOf = (e: HomeEntry) =>
  e.playlist && e.playlistProgress
    ? { name: e.playlist.name, progress: e.playlistProgress }
    : e.collection && e.collectionProgress
      ? { name: e.collection.name, progress: e.collectionProgress }
      : undefined;

/** A title's year: the filename's, else the metadata release year. */
export const yearOf = (i: Schemas["Item"]) =>
  i.parsedYear ??
  (/^\d{4}/.test(i.metadata?.releaseDate ?? "")
    ? Number(i.metadata!.releaseDate!.slice(0, 4))
    : undefined);

/** What a tile of the entry says under its title, as a movie's `1h 20m · 1964`. */
export function entrySub(e: HomeEntry): string {
  const { item } = e;
  if (!item) return "";
  const where = containerOf(e);
  if (where) return placeIn(where.progress, where.name);
  if (item.kind === "movie") return join(runtime(item.metadata?.runtimeMinutes), yearOf(item));
  if (item.kind === "show") return showSub(item, e.showProgress?.seasons);
  if (item.kind === "episode") return episodeSubOut(item, item.showTitle);
  return runtime(item.metadata?.runtimeMinutes);
}

/** A title in progress or up next, as the hero and Also in progress draw it. */
export interface Progressing {
  id: string;
  kind: Schemas["Item"]["kind"];
  title: string;
  /** What is left, as `S1 E5 · 18m left`; the hero adds the episode's title. */
  line: string;
  /** Where its playlist or collection has got to, as `4 of 27 in Mix`. */
  place?: string;
  /** Wide art, server-relative. */
  art?: string;
  /** The hero's art: an episode's show's backdrop. */
  hero?: string;
  fraction?: number;
  step: WatchStep;
  /** Resume: the player takes the position from the server's watch state. */
  play: PlayRequest;
}

/** The entry as drawn in progress; undefined for one that holds no title. */
export function progressing(e: HomeEntry, named: boolean): Progressing | undefined {
  const { item, watchState: w } = e;
  if (!item) return undefined;
  const where = containerOf(e);
  const runtimeMin = item.metadata?.runtimeMinutes;
  // A playlist's row leaves its edition to the server; a collection's movie resumes in its own.
  const editionId = savedEdition(w);
  const play: PlayRequest =
    e.playlist && e.playlistProgress
      ? { id: item.id, playlistId: e.playlist.id, index: e.playlistProgress.index }
      : e.collection && e.collectionProgress
        ? { id: item.id, collectionId: e.collection.id, editionId }
        : { id: item.id, editionId };
  return {
    id: item.id,
    kind: item.kind,
    title: entryTitle(e),
    line: join(
      item.kind === "episode" && epCode(item),
      item.kind === "episode" && named && epTitle(item),
      left(runtimeMin, w?.positionMs ?? 0),
    ),
    place: where && placeIn(where.progress, where.name),
    art: artKey(item, true),
    hero: artKey(e.show ?? item, true),
    fraction: resumeFraction(w, (runtimeMin ?? 0) * 60000),
    step: stepOf(w, runtimeMin),
    play,
  };
}
