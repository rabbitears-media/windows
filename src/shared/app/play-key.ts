// What a title's Play plays, and what the media remote's Play key plays from a
// focused tile: the same as the title's detail page Play or Resume. A movie or
// episode resumes where it has progress, else plays from the start; a show or
// season plays the episode its Play picks.
import { ApiError, type Schemas } from "@rabbit-ears/core";
import {
  episodesOf,
  inProgress,
  items,
  oneShowProgress,
  playTarget,
  showProgress,
  watchState,
  watchStates,
  type Item,
  type WatchState,
  type ViewerCtx,
} from "@rabbit-ears/core/data";

/** No positionMs resumes from the server's watch state; 0 plays from the start. */
export interface PlayRequest {
  id: string;
  positionMs?: number;
  /** Absent plays the default edition. */
  editionId?: string;
  /** Absent leaves the audio track to the server, which picks by the profile's language. */
  audioTrackId?: string;
  /** The playlist it plays in, at row index of its play order. */
  playlistId?: string;
  index?: number;
  /** The collection it plays in; not with playlistId. */
  collectionId?: string;
}

export const resumeOrStart = (
  id: string,
  resumes: boolean,
  editionId?: string,
  audioTrackId?: string,
): PlayRequest =>
  resumes ? { id, editionId, audioTrackId } : { id, positionMs: 0, editionId, audioTrackId };

/** The edition a saved position belongs to; a Resume or Start over plays that one. */
export const savedEdition = (w?: WatchState) => (inProgress(w) ? w?.editionId : undefined);

/** The player route's params; `alone`, as Search plays, lets nothing follow it. */
export function playParams(r: PlayRequest, alone?: boolean): Record<string, string> {
  return {
    id: r.id,
    ...(r.positionMs !== undefined && { positionMs: String(r.positionMs) }),
    ...(r.editionId && { edition: r.editionId }),
    ...(r.audioTrackId && { audio: r.audioTrackId }),
    ...(r.playlistId && { playlist: r.playlistId }),
    ...(r.index !== undefined && { index: String(r.index) }),
    ...(r.collectionId && { collection: r.collectionId }),
    ...(alone && { alone: "1" }),
  };
}

const byNumber = (a: Item, b: Item) => (a.episodeNumber ?? 0) - (b.episodeNumber ?? 0);

// As core's seasonsOf orders them: by number, specials (season 0 or none) last.
const specialsLast = (a: Item, b: Item) => (a.seasonNumber || 99) - (b.seasonNumber || 99);

// A listing's items of a kind a newer server adds are left out.
const isEpisode = (i: Item) => i.kind === "episode";

/** A season's episodes in play order. */
export async function seasonEpisodes(ctx: ViewerCtx, seasonId: string): Promise<Item[]> {
  return (await episodesOf(ctx, seasonId)).filter(isEpisode).sort(byNumber);
}

/** A show's seasons, specials last. */
export async function showSeasons(ctx: ViewerCtx, showId: string): Promise<Item[]> {
  return (await items(ctx.api, { kind: "season", parentId: showId }))
    .filter((s) => s.kind === "season")
    .sort(specialsLast);
}

/** Every episode of seasons in play order, season by season. */
export const episodesIn = async (ctx: ViewerCtx, seasons: Item[]) =>
  (await Promise.all(seasons.map((s) => seasonEpisodes(ctx, s.id)))).flat();

/** One show's progress; from a server without it (before 0.59.0), the show's in all. */
export const showProgressFor = (
  ctx: ViewerCtx,
  showId: string,
  all: () => Promise<Map<string, Schemas["ShowProgress"]>> = () => showProgress(ctx),
) =>
  oneShowProgress(ctx, showId).catch(async (e) => {
    if (!(e instanceof ApiError && e.status === 404)) throw e;
    return (await all()).get(showId);
  });

/** A show's progress with each season's; none from a server without one show's (before 0.59.0). */
export const showProgressOf = async (ctx: ViewerCtx, showId: string) => {
  // Every show's progress lacks seasonProgress, so it is not read.
  const p = await showProgressFor(ctx, showId, async () => new Map());
  return p?.seasonProgress ? p : undefined;
};

/** A season's episodes the profile may see, by its show's progress. */
export const episodeCount = (p: Schemas["ShowProgress"], seasonId: string) =>
  p.seasonProgress?.find((s) => s.seasonId === seasonId)?.episodes ?? 0;

/**
 * A movie or episode itself; a show or season the episode its Play picks,
 * as core's playTarget picks over every episode; none with nothing to play.
 */
export async function titlePlay(
  ctx: ViewerCtx,
  item: Pick<Item, "id" | "kind">,
): Promise<PlayRequest | undefined> {
  const progress = item.kind === "show" ? await showProgressOf(ctx, item.id) : undefined;
  if (progress) {
    const next = progress.nextEpisodeId;
    if (next) {
      const w = await watchState(ctx, next);
      return resumeOrStart(next, inProgress(w), savedEdition(w));
    }
    // No next one, as with every episode watched: the first plays from the start.
    const seasons = await showSeasons(ctx, item.id);
    const first = seasons.find((s) => episodeCount(progress, s.id) > 0);
    const episode = first && (await seasonEpisodes(ctx, first.id))[0];
    return episode && resumeOrStart(episode.id, false);
  }
  if (item.kind === "show" || item.kind === "season") {
    const [episodes, states] = await Promise.all([
      item.kind === "show"
        ? showSeasons(ctx, item.id).then((seasons) => episodesIn(ctx, seasons))
        : seasonEpisodes(ctx, item.id),
      watchStates(ctx, item.id),
    ]);
    const target = playTarget(episodes, states);
    return (
      target &&
      resumeOrStart(target.episode.id, target.resume, savedEdition(states.get(target.episode.id)))
    );
  }
  const w = await watchState(ctx, item.id);
  return resumeOrStart(item.id, inProgress(w), savedEdition(w));
}
