// Search: the server's answer to the typed text, as a row of tiles for movies
// and one for TV, each marked with how much of it the profile has watched.
// The music, YouTube and people the server also finds this client does not
// yet open, so they are left out.
import { ok, type Schemas } from "@rabbit-ears/core";
import {
  showProgress,
  title as itemTitle,
  watchState,
  type Item,
  type ViewerCtx,
} from "@rabbit-ears/core/data";
import { episodeSubOut, join, runtime, showSub } from "@rabbit-ears/core/format";
import type { WatchStep } from "@rabbit-ears/core/watched";
import { showStep } from "./home";
import type { Change } from "./model";
import { titleMarks, yearOf } from "./library";
import { showProgressFor } from "./play-key";

export type Section = "movies" | "tv";

/** The sections in the order they show. */
export const SECTIONS: { key: Section; title: string }[] = [
  { key: "movies", title: "Movies" },
  { key: "tv", title: "TV" },
];

/** One match: what its tile draws; it opens the title's page. */
export interface Hit {
  id: string;
  kind: Item["kind"];
  title: string;
  line: string;
  /** Server-relative. */
  art?: string;
  /** How much is watched, for the corner mark; a watched one has none. */
  step?: WatchStep;
  progress?: number;
}

export type Hits = Partial<Record<Section, Hit[]>>;

const LIMIT = 20;
const QUERY_MAX = 200;
export const UNAVAILABLE = "Search isn’t available right now.";

/** The query as the server takes it; empty asks for nothing. */
export const queryOf = (text: string) => text.trim().slice(0, QUERY_MAX);

/** What read answers for each of items, by id, all asked at once. */
const byId = async <T>(items: Item[], read: (id: string) => Promise<T>) =>
  new Map(await Promise.all(items.map(async (i) => [i.id, await read(i.id)] as const)));

/**
 * The matches of q with their marks; a section with none is left out. A mark
 * that can't be read is reported and left off its hit.
 */
export async function search(
  ctx: ViewerCtx,
  q: string,
  report: (context: string, e: unknown) => void,
): Promise<Hits> {
  const answer = await ok(ctx.api.GET("/search", { params: { query: { q, limit: LIMIT } } }));
  // A match of a kind a newer server adds is left out.
  const found = {
    movies: answer.movies.filter((i) => i.kind === "movie"),
    shows: answer.shows.filter((i) => i.kind === "show"),
    episodes: answer.episodes.filter((i) => i.kind === "episode"),
  };
  let every: Promise<Map<string, Schemas["ShowProgress"]>> | undefined;
  // null: the mark couldn't be read.
  const unread = (e: unknown) => {
    report("search.marks", e);
    return null;
  };
  const progressOf = (showId: string) =>
    showProgressFor(ctx, showId, () => (every ??= showProgress(ctx))).catch(unread);
  const [states, progress] = await Promise.all([
    byId([...found.movies, ...found.episodes], (id) => watchState(ctx, id).catch(unread)),
    byId(found.shows, progressOf),
  ]);
  const hit = (i: Item): Hit => {
    const base = { id: i.id, kind: i.kind, title: itemTitle(i), art: i.posterUrl };
    const minutes = i.metadata?.runtimeMinutes;
    if (i.kind === "show") {
      const p = progress.get(i.id) ?? undefined;
      return { ...base, line: showSub(i, p?.seasons), step: showStep(p) };
    }
    const w = states.get(i.id);
    return {
      ...base,
      line:
        i.kind === "episode" ? episodeSubOut(i, i.showTitle) : join(runtime(minutes), yearOf(i)),
      ...(w !== null && titleMarks(w, minutes)),
    };
  };
  const hits: Hits = {
    movies: found.movies.map(hit),
    tv: [...found.episodes, ...found.shows].map(hit),
  };
  return Object.fromEntries(Object.entries(hits).filter(([, h]) => h.length));
}

const listed = (hits: Hits) => Object.values(hits).flatMap((h) => h ?? []);

/**
 * Whether changes may touch hits: any change at all while they are not known or the batch is
 * empty, one naming a hit or its show, or, with a show among the hits, one naming no show (an
 * episode another device watched, which may be any show's).
 */
export function touches(hits: Hits | undefined, changes: Change[]): boolean {
  if (!hits || !changes.length) return true;
  const ids = new Set(listed(hits).map((h) => h.id));
  return changes.some((c) => ids.has(c.id) || (c.showId ? ids.has(c.showId) : anyShow(hits, c)));
}

/** Whether change may be any show's among hits: one names no hit nor show, with a show among them. */
export const anyShow = (hits: Hits | undefined, change: Change) =>
  !!hits &&
  !change.showId &&
  listed(hits).some((h) => h.kind === "show") &&
  !listed(hits).some((h) => h.id === change.id);

/** The last search of each profile, kept while the app runs, as the tab is taken down when left. */
const kept = new Map<string, { query: string; hits?: Hits }>();

export const keptSearch = (profileId: string) => kept.get(profileId);

export const keepSearch = (profileId: string, query: string, hits?: Hits) =>
  kept.set(profileId, { query, hits });
