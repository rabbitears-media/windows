import { describe, expect, it } from "vitest";
import { playParams, showEpisodes, titlePlay } from "../src/shared/app/play-key";
import { PROFILE, fakeServer, item, notFound, page, state } from "./support";

describe("titlePlay", () => {
  it("resumes a movie in progress from the server's watch state", async () => {
    const movie = item("movie");
    const s = fakeServer({
      [`GET /profiles/${PROFILE}/watch-state/${movie.id}`]: state(movie.id, { positionMs: 60000 }),
    });
    expect(await titlePlay(s.ctx, movie)).toEqual({ id: movie.id });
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

  it("resumes the show's episode in progress, reading only the show's states", async () => {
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
});

describe("showEpisodes", () => {
  it("leaves out a season or an episode of a kind a newer server adds", async () => {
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
    expect(await showEpisodes(s.ctx, show.id)).toEqual({ seasons: [s1], episodes: [e1] });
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

  it("marks a play alone, as Search plays", () => {
    expect(playParams({ id: "a" }, true)).toEqual({ id: "a", alone: "1" });
  });
});
