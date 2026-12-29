// What a title's Play plays, and what the media remote's Play key plays from a
// focused tile: the same as the title's detail page Play or Resume. A movie or
// episode resumes where it has progress, else plays from the start; a show or
// season plays the episode its Play picks.
import {
  episodesOf,
  inProgress,
  playTarget,
  seasonsOf,
  watchState,
  watchStates,
  type Item,
  type ViewerCtx,
} from "@rabbit-ears/core/data";

/** No positionMs resumes from the server's watch state; 0 plays from the start. */
export interface PlayRequest {
  id: string;
  positionMs?: number;
  /** Absent plays the default edition. */
  editionId?: string;
  /** The playlist it plays in, at row index of its play order. */
  playlistId?: string;
  index?: number;
  /** The collection it plays in; not with playlistId. */
  collectionId?: string;
}

export const resumeOrStart = (id: string, resumes: boolean): PlayRequest =>
  resumes ? { id } : { id, positionMs: 0 };

/** The player route's params; `alone`, as Search plays, lets nothing follow it. */
export function playParams(r: PlayRequest, alone?: boolean): Record<string, string> {
  return {
    id: r.id,
    ...(r.positionMs !== undefined && { positionMs: String(r.positionMs) }),
    ...(r.editionId && { edition: r.editionId }),
    ...(r.playlistId && { playlist: r.playlistId }),
    ...(r.index !== undefined && { index: String(r.index) }),
    ...(r.collectionId && { collection: r.collectionId }),
    ...(alone && { alone: "1" }),
  };
}

const byNumber = (a: Item, b: Item) => (a.episodeNumber ?? 0) - (b.episodeNumber ?? 0);

// A listing's items of a kind a newer server adds are left out.
const isEpisode = (i: Item) => i.kind === "episode";

/** A season's episodes in play order. */
export async function seasonEpisodes(ctx: ViewerCtx, seasonId: string): Promise<Item[]> {
  return (await episodesOf(ctx, seasonId)).filter(isEpisode).sort(byNumber);
}

/** A show's seasons, specials last, and every episode in play order, season by season. */
export async function showEpisodes(
  ctx: ViewerCtx,
  showId: string,
): Promise<{ seasons: Item[]; episodes: Item[] }> {
  const { seasons: all, episodes } = await seasonsOf(ctx, showId);
  const seasons = all.filter((s) => s.kind === "season");
  return {
    seasons,
    episodes: seasons.flatMap((s) => (episodes.get(s.id) ?? []).filter(isEpisode).sort(byNumber)),
  };
}

/** A movie or episode itself; a show or season the episode its Play picks; none with nothing to play. */
export async function titlePlay(
  ctx: ViewerCtx,
  item: Pick<Item, "id" | "kind">,
): Promise<PlayRequest | undefined> {
  if (item.kind === "show" || item.kind === "season") {
    const [episodes, states] = await Promise.all([
      item.kind === "show"
        ? showEpisodes(ctx, item.id).then((x) => x.episodes)
        : seasonEpisodes(ctx, item.id),
      watchStates(ctx, item.id),
    ]);
    const target = playTarget(episodes, states);
    return target && resumeOrStart(target.episode.id, target.resume);
  }
  return resumeOrStart(item.id, inProgress(await watchState(ctx, item.id)));
}
