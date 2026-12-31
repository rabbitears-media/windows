import { describe, expect, it } from "vitest";
import { episodesIn, playParams, showSeasons, titlePlay } from "../src/shared/app/play-key";
import { PROFILE, fakeServer, item, json, notFound, page, state, type Call } from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;
const PROGRESS = `/profiles/${PROFILE}/show-progress`;

describe("titlePlay", () => {
  it("resumes a movie in progress from the server's watch state", async () => {
    const movie = item("movie");
    const s = fakeServer({
      [`GET /profiles/${PROFILE}/watch-state/${movie.id}`]: state(movie.id, { positionMs: 60000 }),
    });
    expect(await titlePlay(s.ctx, movie)).toEqual({ id: movie.id });
  });

  it("resumes a movie in the edition its position was saved in", async () => {
    const movie = item("movie");
    const s = fakeServer({
      [`GET /profiles/${PROFILE}/watch-state/${movie.id}`]: state(movie.id, {
        positionMs: 60000,
        editionId: "extended",
      }),
    });
    expect(await titlePlay(s.ctx, movie)).toEqual({ id: movie.id, editionId: "extended" });
  });

  it("plays a movie watched through, or begun in an edition and put back, from the start in the default", async () => {
    const movie = item("movie");
    const s = fakeServer({
      [`GET /profiles/${PROFILE}/watch-state/${movie.id}`]: state(movie.id, {
        watched: true,
        editionId: "extended",
      }),
    });
    expect(await titlePlay(s.ctx, movie)).toEqual({ id: movie.id, positionMs: 0 });
  });

  it("plays a movie with no watch state from the start", async () => {
    const movie = item("movie");
    const s = fakeServer({ [`GET /profiles/${PROFILE}/watch-state/${movie.id}`]: notFound });
    expect(await titlePlay(s.ctx, movie)).toEqual({ id: movie.id, positionMs: 0 });
  });

  it("plays a watched episode without a position from the start", async () => {
    const ep = item("episode");
    const s = fakeServer({
      [`GET /profiles/${PROFILE}/watch-state/${ep.id}`]: state(ep.id, { watched: true }),
    });
    expect(await titlePlay(s.ctx, ep)).toEqual({ id: ep.id, positionMs: 0 });
  });

  it("resumes the show's episode in progress from its every episode and state, from a server without one show's progress", async () => {
    const show = item("show");
    const s1 = item("season", { seasonNumber: 1, parentId: show.id });
    const e1 = item("episode", { seasonNumber: 1, episodeNumber: 1, parentId: s1.id });
    const e2 = item("episode", { seasonNumber: 1, episodeNumber: 2, parentId: s1.id });
    const s = fakeServer({
      "GET /items": (c) =>
        c.query.get("kind") === "season"
          ? page([s1])
          : c.query.get("parentId") === s1.id
            ? page([e1, e2])
            : page([]),
      [`GET /profiles/${PROFILE}/watch-state`]: page([
        state(e1.id, { watched: true }),
        state(e2.id, { positionMs: 90000 }),
      ]),
    });
    expect(await titlePlay(s.ctx, show)).toEqual({ id: e2.id });
    expect(s.to(`/profiles/${PROFILE}/watch-state`)[0].query.get("parentId")).toBe(show.id);
  });

  describe("of a show from a server without its progress, as the server picks its next episode", () => {
    const show = item("show");
    const serving = (
      seasons: ReturnType<typeof item>[],
      episodes: ReturnType<typeof item>[],
      states: unknown[],
    ) =>
      fakeServer({
        "GET /items": (c) => page(c.query.get("kind") === "season" ? seasons : episodes),
        [`GET ${STATES}`]: page(states),
      });

    it("orders played times by the instant, not as text", async () => {
      const s1 = item("season", { seasonNumber: 1, parentId: show.id });
      const [e1, e2, e3] = [1, 2, 3].map((n) =>
        item("episode", { seasonNumber: 1, episodeNumber: n, parentId: s1.id }),
      );
      const s = serving(
        [s1],
        [e1, e2, e3],
        [
          state(e1.id, { watched: true, lastPlayedAt: "2026-01-01T00:00:22.131Z" }),
          state(e2.id, { watched: true, lastPlayedAt: "2026-01-01T00:00:22.13Z" }),
        ],
      );
      expect(await titlePlay(s.ctx, show)).toEqual({ id: e2.id, positionMs: 0 });
    });

    it("takes an episode as special by its season's number, not its own", async () => {
      const s1 = item("season", { seasonNumber: 1, parentId: show.id });
      const s0 = item("season", { seasonNumber: 0, parentId: show.id });
      const a = item("episode", { episodeNumber: 1, parentId: s1.id });
      const b = item("episode", { episodeNumber: 1, parentId: s0.id });
      const s = serving([s0, s1], [a, b], [state(a.id, { watched: true })]);
      expect(await titlePlay(s.ctx, show)).toEqual({ id: a.id, positionMs: 0 });
    });

    it("breaks a tie of episode numbers by id", async () => {
      const s1 = item("season", { seasonNumber: 1, parentId: show.id });
      const low = item("episode", {
        id: "0190a000-0000-7000-8000-00000000aaaa",
        episodeNumber: 1,
        parentId: s1.id,
      });
      const high = item("episode", {
        id: "0190a000-0000-7000-8000-00000000bbbb",
        episodeNumber: 1,
        parentId: s1.id,
      });
      const s = serving([s1], [high, low], []);
      expect(await titlePlay(s.ctx, show)).toEqual({ id: low.id, positionMs: 0 });
    });
  });

  it("resumes a season's episode in the edition its position was saved in", async () => {
    const season = item("season", { seasonNumber: 2 });
    const e1 = item("episode", { seasonNumber: 2, episodeNumber: 1 });
    const s = fakeServer({
      "GET /items": page([e1]),
      [`GET /profiles/${PROFILE}/watch-state`]: page([
        state(e1.id, { positionMs: 60000, editionId: "extended" }),
      ]),
    });
    expect(await titlePlay(s.ctx, season)).toEqual({ id: e1.id, editionId: "extended" });
  });

  it("starts a season's episode after the last watched one from the start", async () => {
    const season = item("season", { seasonNumber: 2 });
    const e1 = item("episode", { seasonNumber: 2, episodeNumber: 1 });
    const e2 = item("episode", { seasonNumber: 2, episodeNumber: 2 });
    const e3 = item("episode", { seasonNumber: 2, episodeNumber: 3 });
    const s = fakeServer({
      "GET /items": page([e3, e1, e2]),
      [`GET /profiles/${PROFILE}/watch-state`]: page([state(e1.id, { watched: true })]),
    });
    expect(await titlePlay(s.ctx, season)).toEqual({ id: e2.id, positionMs: 0 });
    expect(s.to("/items")[0].query.get("parentId")).toBe(season.id);
  });

  it("has nothing to play for a show without episodes", async () => {
    const show = item("show");
    const s = fakeServer({
      "GET /items": page([]),
      [`GET /profiles/${PROFILE}/watch-state`]: page([]),
    });
    expect(await titlePlay(s.ctx, show)).toBeUndefined();
  });

  describe("of a show from its progress", () => {
    const show = item("show");
    const s1 = item("season", { seasonNumber: 1, parentId: show.id });
    const s2 = item("season", { seasonNumber: 2, parentId: show.id });
    const e21 = item("episode", { seasonNumber: 2, episodeNumber: 1, parentId: s2.id });
    const e22 = item("episode", { seasonNumber: 2, episodeNumber: 2, parentId: s2.id });
    const progress = (o: object) => ({
      showId: show.id,
      seasons: 2,
      episodes: 2,
      unwatched: 0,
      inProgress: false,
      seasonProgress: [
        { seasonId: s1.id, episodes: 0, unwatched: 0, inProgress: false, watchStep: 100 },
        { seasonId: s2.id, episodes: 2, unwatched: 0, inProgress: false, watchStep: 100 },
      ],
      ...o,
    });
    const routes = (o: object) => ({
      [`GET ${PROGRESS}/${show.id}`]: progress(o),
      "GET /items": (c: Call) =>
        c.query.get("kind") === "season"
          ? page([s2, s1])
          : page(c.query.get("parentId") === s2.id ? [e22, e21] : []),
      [`GET ${STATES}/${e22.id}`]: state(e22.id, { positionMs: 60000 }),
      [`GET ${STATES}/${e21.id}`]: notFound,
    });
    const asked = (s: ReturnType<typeof fakeServer>) =>
      s.calls.map((c) => [c.path, c.query.get("parentId")].filter(Boolean).join("?"));

    it("resumes its next episode in progress, reading that episode's state alone", async () => {
      const s = fakeServer(routes({ nextEpisodeId: e22.id }));
      expect(await titlePlay(s.ctx, show)).toEqual({ id: e22.id });
      expect(asked(s)).toEqual([`${PROGRESS}/${show.id}`, `${STATES}/${e22.id}`]);
    });

    it("resumes its next episode in the edition its position was saved in", async () => {
      const s = fakeServer({
        ...routes({ nextEpisodeId: e22.id }),
        [`GET ${STATES}/${e22.id}`]: state(e22.id, { positionMs: 60000, editionId: "extended" }),
      });
      expect(await titlePlay(s.ctx, show)).toEqual({ id: e22.id, editionId: "extended" });
    });

    it("starts its next episode not begun from the start", async () => {
      const s = fakeServer(routes({ nextEpisodeId: e21.id }));
      expect(await titlePlay(s.ctx, show)).toEqual({ id: e21.id, positionMs: 0 });
    });

    it("starts its first episode with no next one, as with every one watched", async () => {
      const s = fakeServer(routes({}));
      expect(await titlePlay(s.ctx, show)).toEqual({ id: e21.id, positionMs: 0 });
      expect(asked(s)).toEqual([`${PROGRESS}/${show.id}`, `/items?${show.id}`, `/items?${s2.id}`]);
    });

    it("has nothing to play without episodes", async () => {
      const s = fakeServer({
        [`GET ${PROGRESS}/${show.id}`]: { ...progress({ episodes: 0 }), seasonProgress: [] },
        "GET /items": page([s1]),
      });
      expect(await titlePlay(s.ctx, show)).toBeUndefined();
      expect(s.calls.filter((c) => c.query.get("kind") === "episode")).toEqual([]);
    });

    it("fails as its progress fails other than not found, reading no episode", async () => {
      const s = fakeServer({
        ...routes({}),
        [`GET ${PROGRESS}/${show.id}`]: () => json({ message: "boom" }, 503),
      });
      await expect(titlePlay(s.ctx, show)).rejects.toMatchObject({ status: 503 });
      expect(asked(s)).toEqual([`${PROGRESS}/${show.id}`]);
    });
  });
});

describe("showSeasons and episodesIn", () => {
  it("leave out a season or an episode of a kind a newer server adds", async () => {
    const show = item("show");
    const s1 = item("season", { seasonNumber: 1, parentId: show.id });
    const e1 = item("episode", { seasonNumber: 1, episodeNumber: 1, parentId: s1.id });
    const other = (kind: string) => item(kind as "season");
    const s = fakeServer({
      "GET /items": (c) =>
        c.query.get("kind") === "season"
          ? page([s1, other("hologram")])
          : page([e1, other("hologram")]),
    });
    const seasons = await showSeasons(s.ctx, show.id);
    expect(seasons).toEqual([s1]);
    expect(await episodesIn(s.ctx, seasons)).toEqual([e1]);
  });
});

describe("playParams", () => {
  it("leaves the position out to resume and names 0 to start over", () => {
    expect(playParams({ id: "a" })).toEqual({ id: "a" });
    expect(playParams({ id: "a", positionMs: 0 })).toEqual({ id: "a", positionMs: "0" });
  });

  it("names the edition and the playlist row or collection it plays in", () => {
    expect(playParams({ id: "a", playlistId: "p", index: 0 })).toEqual({
      id: "a",
      playlist: "p",
      index: "0",
    });
    expect(playParams({ id: "a", collectionId: "c", editionId: "e" })).toEqual({
      id: "a",
      collection: "c",
      edition: "e",
    });
  });

  it("names an audio track picked", () => {
    expect(playParams({ id: "a", audioTrackId: "t" })).toEqual({ id: "a", audio: "t" });
  });

  it("marks a play alone, as Search plays", () => {
    expect(playParams({ id: "a" }, true)).toEqual({ id: "a", alone: "1" });
  });
});
