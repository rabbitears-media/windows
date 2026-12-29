// A Movies or TV tab's titles as the server lists them for the profile, each
// with how much of it is watched, and the sort and the Unwatched filter the
// tab offers.
import type { Schemas } from "@rabbit-ears/core";
import {
  items,
  showProgress,
  title as itemTitle,
  watchStates,
  type ViewerCtx,
} from "@rabbit-ears/core/data";
import { join, plural, runtime, showSub } from "@rabbit-ears/core/format";
import { containerStep, titleStep, type WatchStep } from "@rabbit-ears/core/watched";

export type ItemKind = "movie" | "show";

export interface Title {
  id: string;
  kind: ItemKind;
  title: string;
  sortTitle: string;
  year?: number;
  addedAt: number;
  /** Server-relative. */
  poster?: string;
  /** The line under the title: `2h 46m · 2024`, `50m · 2 seasons`. */
  line: string;
  /** Episodes or the movie itself not watched. */
  unwatched: number;
  step: WatchStep;
  /** How far into a movie a play resumes; none for a show. */
  progress?: number;
  lastPlayedAt?: number;
}

export type Sort = "added" | "title" | "released" | "watched";
export const SORTS: { key: Sort; title: string }[] = [
  { key: "added", title: "Recently added" },
  { key: "title", title: "Title" },
  { key: "released", title: "Released" },
  { key: "watched", title: "Last watched" },
];

export interface Filters {
  unwatched: boolean;
}

const natural = (a: string, b: string) =>
  a.localeCompare(b, undefined, { numeric: true, sensitivity: "base" });

const ms = (iso?: string) => (iso ? Date.parse(iso) : undefined);

export const yearOf = (i: Schemas["Item"]) =>
  i.parsedYear ??
  (/^\d{4}/.test(i.metadata?.releaseDate ?? "")
    ? Number(i.metadata!.releaseDate!.slice(0, 4))
    : undefined);

/** The movies or shows the profile sees, each with its watch state's or its show progress's step. */
export async function loadTitles(ctx: ViewerCtx, kind: ItemKind): Promise<Title[]> {
  const [listed, states, progress] = await Promise.all([
    items(ctx.api, { kind }),
    kind === "movie" ? watchStates(ctx) : undefined,
    kind === "show" ? showProgress(ctx) : undefined,
  ]);
  // An item of a kind a newer server adds is left out.
  const all = listed.filter((i) => i.kind === kind);
  return all.map((i): Title => {
    const name = itemTitle(i);
    const minutes = i.metadata?.runtimeMinutes;
    const year = yearOf(i);
    const base = {
      id: i.id,
      kind,
      title: name,
      sortTitle: i.sortTitle || name,
      year,
      addedAt: Date.parse(i.addedAt),
      poster: i.posterUrl,
    };
    if (kind === "show") {
      const p = progress?.get(i.id);
      return {
        ...base,
        line: showSub(i, p?.seasons),
        unwatched: p?.unwatched ?? 0,
        // A show the progress omits, as a kid's an adult hides, is left unmarked.
        step: p
          ? (p.watchStep ??
            containerStep({
              total: p.episodes,
              watched: p.episodes - p.unwatched,
              started: p.inProgress,
            }))
          : 100,
        lastPlayedAt: ms(p?.lastPlayedAt),
      };
    }
    const w = states?.get(i.id);
    const watched = !!w?.watched;
    const position = w?.positionMs ?? 0;
    return {
      ...base,
      line: join(runtime(minutes), year),
      unwatched: watched ? 0 : 1,
      step: w ? (w.watchStep ?? titleStep(watched, position, minutes && minutes * 60000)) : 0,
      progress:
        !watched && position > 0 && minutes ? Math.min(1, position / (minutes * 60000)) : undefined,
      lastPlayedAt: ms(w?.lastPlayedAt),
    };
  });
}

/**
 * The titles that match, in the sort's order, its default direction or
 * reversed. A title without the sort's value goes last either way, and ties
 * fall to when it was added, then its id.
 */
export function grid(titles: Title[], filters: Filters, sort: Sort, reversed: boolean): Title[] {
  const lacks = (t: Title) =>
    sort === "released" ? t.year === undefined : sort === "watched" && t.lastPlayedAt === undefined;
  // Whether a precedes b in the sort's default direction.
  const precedes = (a: Title, b: Title) => {
    if (sort === "title") {
      const order = natural(a.sortTitle, b.sortTitle);
      return order === 0 ? a.id < b.id : order < 0;
    }
    const key = (t: Title) =>
      sort === "released" ? (t.year ?? 0) : sort === "watched" ? (t.lastPlayedAt ?? 0) : 0;
    const [x, y] = [key(a), key(b)];
    if (x !== y) return x > y;
    return a.addedAt !== b.addedAt ? a.addedAt > b.addedAt : a.id > b.id;
  };
  return titles
    .filter((t) => !filters.unwatched || t.unwatched > 0)
    .sort((a, b) => {
      const [x, y] = [lacks(a), lacks(b)];
      if (x !== y) return x ? 1 : -1;
      const [first, second] = reversed ? [b, a] : [a, b];
      return precedes(first, second) ? -1 : precedes(second, first) ? 1 : 0;
    });
}

/** `12 movies`, or with a filter on `3 of 12 movies`. */
export function caption(kind: ItemKind, total: number, shown: number, filtered: boolean): string {
  const all = plural(total, kind);
  return filtered ? `${shown.toLocaleString()} of ${all}` : all;
}

/** The sort and direction chosen for a profile's tab, for as long as the app runs. */
const sorts = new Map<string, { sort: Sort; reversed: boolean; filters: Filters }>();

export function choices(profileId: string, kind: ItemKind) {
  const key = `${profileId}:${kind}`;
  let c = sorts.get(key);
  if (!c) sorts.set(key, (c = { sort: "added", reversed: false, filters: { unwatched: false } }));
  return c;
}
