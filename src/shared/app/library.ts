// A Movies or TV tab's titles as the server lists them for the profile, each
// with how much of it is watched, and the sort and the Unwatched filter the
// tab offers.
import type { Schemas } from "@rabbit-ears/core";
import {
  items,
  showProgress,
  title as itemTitle,
  watchState,
  watchStates,
  type ViewerCtx,
  type WatchState,
} from "@rabbit-ears/core/data";
import { join, plural, runtime, showSub } from "@rabbit-ears/core/format";
import type { WatchStep } from "@rabbit-ears/core/watched";
import { showStep, stepOf } from "./home";
import type { Change } from "./model";
import { showProgressFor } from "./play-key";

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
  /** A movie's runtime, which its step and progress are of. */
  minutes?: number;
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

const natural = new Intl.Collator(undefined, { numeric: true, sensitivity: "base" }).compare;

const ms = (iso?: string) => (iso ? Date.parse(iso) : undefined);

export const yearOf = (i: Schemas["Item"]) =>
  i.parsedYear ??
  (/^\d{4}/.test(i.metadata?.releaseDate ?? "")
    ? Number(i.metadata!.releaseDate!.slice(0, 4))
    : undefined);

/**
 * The movies or shows the profile sees, each with its watch state's or its
 * show progress's step; marks that can't be read are reported and left off.
 */
export async function loadTitles(
  ctx: ViewerCtx,
  kind: ItemKind,
  report: (context: string, e: unknown) => void,
): Promise<Title[]> {
  // null: the marks couldn't be read.
  const marks = <T>(read: Promise<T>) =>
    read.catch((e) => {
      report("library.marks", e);
      return null;
    });
  const [listed, states, progress] = await Promise.all([
    items(ctx.api, { kind }),
    kind === "movie" ? marks(watchStates(ctx)) : undefined,
    kind === "show" ? marks(showProgress(ctx)) : undefined,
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
      return { ...base, line: showSub(i, p?.seasons), ...(progress ? showWatch(p) : unread) };
    }
    return {
      ...base,
      line: join(runtime(minutes), year),
      minutes,
      ...(states ? movieWatch(states.get(i.id), minutes) : unread),
    };
  });
}

/** A title whose watch mark couldn't be read: unmarked, and kept under Unwatched. */
const unread = { unwatched: 1, step: 100 };

/** What a show's tile shows of its progress; a show the progress omits, as a kid's an adult hides, is left unmarked. */
const showWatch = (p: Schemas["ShowProgress"] | undefined) => ({
  unwatched: p?.unwatched ?? 0,
  step: showStep(p),
  lastPlayedAt: ms(p?.lastPlayedAt),
});

/** A movie's or episode's step, and how far into its runtime a play resumes; a watched one has no bar. */
export function titleMarks(w: WatchState | undefined, minutes: number | undefined) {
  const position = w?.positionMs ?? 0;
  return {
    step: stepOf(w, minutes),
    progress:
      !w?.watched && position > 0 && minutes
        ? Math.min(1, position / (minutes * 60000))
        : undefined,
  };
}

/** What a movie's tile shows of its watch state. */
const movieWatch = (w: WatchState | undefined, minutes: number | undefined) => ({
  unwatched: w?.watched ? 0 : 1,
  ...titleMarks(w, minutes),
  lastPlayedAt: ms(w?.lastPlayedAt),
});

/**
 * Whether change may be any show's of titles: it names neither a title nor
 * its show, as another device's watch names an episode.
 */
export const anyShow = (titles: Title[], change: Change) =>
  !change.showId &&
  titles.some((t) => t.kind === "show") &&
  !titles.some((t) => t.id === change.id);

/** The most named titles read one request each; a bulk mark names hundreds, which one list read answers in pages. */
const PER_TITLE_READS = 10;

/**
 * Each of titles a change names, read again: a movie's watch state, a show's
 * progress, named by the show or by its episode's or season's. For a change
 * that may be any show's, or that names more than a few titles, the whole list
 * is read again.
 */
export async function reread(ctx: ViewerCtx, titles: Title[], changes: Change[]): Promise<Title[]> {
  const named = new Set(changes.flatMap((c) => [c.id, c.showId]));
  const hit = titles.filter((t) => named.has(t.id));
  const many = hit.length > PER_TITLE_READS;
  if (changes.some((c) => anyShow(titles, c)) || (many && hit[0].kind === "show")) {
    const all = await showProgress(ctx);
    return titles.map((t) => ({ ...t, ...showWatch(all.get(t.id)) }));
  }
  if (many) {
    const all = await watchStates(ctx);
    return hit.map((t) => ({ ...t, ...movieWatch(all.get(t.id), t.minutes) }));
  }
  return Promise.all(
    hit.map(async (t) =>
      t.kind === "show"
        ? { ...t, ...showWatch(await showProgressFor(ctx, t.id)) }
        : { ...t, ...movieWatch(await watchState(ctx, t.id), t.minutes) },
    ),
  );
}

/** titles with each of fresh in place of the title of its id. */
export function patch(titles: Title[], fresh: Title[]) {
  const byId = new Map(fresh.map((f) => [f.id, f]));
  return titles.map((t) => byId.get(t.id) ?? t);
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
