// Search: the server's answer to the typed text, as a row of tiles for movies
// and one for TV, each marked with how much of it the profile has watched.
// The music, YouTube and people the server also finds this client does not
// yet open, so they are left out.
import { ApiError, ok, type Schemas } from "@rabbit-ears/core";
import {
  oneShowProgress,
  showProgress,
  title as itemTitle,
  watchState,
  type Item,
  type ViewerCtx,
} from "@rabbit-ears/core/data";
import { episodeSubOut, join, runtime, showSub } from "@rabbit-ears/core/format";
import { containerStep, titleStep, type WatchStep } from "@rabbit-ears/core/watched";
import { yearOf } from "./library";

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

/** The matches of q with their marks; a section with none is left out. */
export async function search(ctx: ViewerCtx, q: string): Promise<Hits> {
  const answer = await ok(ctx.api.GET("/search", { params: { query: { q, limit: LIMIT } } }));
  // A match of a kind a newer server adds is left out.
  const found = {
    movies: answer.movies.filter((i) => i.kind === "movie"),
    shows: answer.shows.filter((i) => i.kind === "show"),
    episodes: answer.episodes.filter((i) => i.kind === "episode"),
  };
  let every: Promise<Map<string, Schemas["ShowProgress"]>> | undefined;
  // A show without progress of its own, as one the server omits or any before
  // 0.59.0, is found among every show's.
  const progressOf = (showId: string) =>
    oneShowProgress(ctx, showId).catch((e) => {
      if (!(e instanceof ApiError && e.status === 404)) throw e;
      return (every ??= showProgress(ctx)).then((all) => all.get(showId));
    });
  const [states, progress] = await Promise.all([
    byId([...found.movies, ...found.episodes], (id) => watchState(ctx, id)),
    byId(found.shows, progressOf),
  ]);
  const hit = (i: Item): Hit => {
    const base = { id: i.id, kind: i.kind, title: itemTitle(i), art: i.posterUrl };
    const minutes = i.metadata?.runtimeMinutes;
    if (i.kind === "show") {
      const p = progress.get(i.id);
      return {
        ...base,
        line: showSub(i, p?.seasons),
        step: p
          ? (p.watchStep ??
            containerStep({
              total: p.episodes,
              watched: p.episodes - p.unwatched,
              started: p.inProgress,
            }))
          : 100,
      };
    }
    const w = states.get(i.id);
    const watched = !!w?.watched;
    const position = w?.positionMs ?? 0;
    return {
      ...base,
      line:
        i.kind === "episode" ? episodeSubOut(i, i.showTitle) : join(runtime(minutes), yearOf(i)),
      step: w ? (w.watchStep ?? titleStep(watched, position, minutes && minutes * 60000)) : 0,
      progress:
        !watched && position > 0 && minutes ? Math.min(1, position / (minutes * 60000)) : undefined,
    };
  };
  const hits: Hits = {
    movies: found.movies.map(hit),
    tv: [...found.episodes, ...found.shows].map(hit),
  };
  return Object.fromEntries(Object.entries(hits).filter(([, h]) => h.length));
}

/** The last search of each profile, kept while the app runs, as the tab is taken down when left. */
const kept = new Map<string, { query: string; hits?: Hits }>();

export const keptSearch = (profileId: string) => kept.get(profileId);

export const keepSearch = (profileId: string, query: string, hits?: Hits) =>
  kept.set(profileId, { query, hits });
