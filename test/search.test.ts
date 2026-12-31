import { act, cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { createApi } from "@rabbit-ears/core";
import { createElement } from "react";
import { describe, expect, it, onTestFinished, vi } from "vitest";
import {
  UNAVAILABLE,
  anyShow,
  queryOf,
  search,
  touches,
  type Hits,
} from "../src/shared/app/search";
import { AGGREGATE_MS } from "../src/shared/ui/shown";
import { SearchScreen } from "../src/xbox/screens/search";
import {
  PROFILE,
  browsing,
  fakeServer,
  item,
  json,
  notFound,
  page,
  renderScreen,
  state,
} from "./support";

const empty = {
  movies: [],
  shows: [],
  episodes: [],
  people: [],
  artists: [],
  albums: [],
  songs: [],
  channels: [],
  videos: [],
};

const none = () => {};

const STATES = `/profiles/${PROFILE}/watch-state`;
const PROGRESS = `/profiles/${PROFILE}/show-progress`;

/** The ctx of s over a fetch that answers a turn late, and the most requests it had open at once. */
function overlapping(s: ReturnType<typeof fakeServer>) {
  let open = 0;
  const seen = { most: 0 };
  const fetch = async (req: Request) => {
    seen.most = Math.max(seen.most, ++open);
    await new Promise((r) => setTimeout(r, 0));
    const res = await s.fetch(req);
    open--;
    return res;
  };
  return { ctx: { ...s.ctx, api: createApi({ baseUrl: "http://s/api/v2", fetch }) }, seen };
}

describe("search", () => {
  it("asks the server for q and marks each title by its own state, read at once", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 100 };
    const movie = item("movie", { parsedYear: 2021, metadata: meta, posterUrl: "/p" });
    const ep = item("episode", {
      showTitle: "The Show",
      metadata: { ...meta, runtimeMinutes: 30 },
    });
    const show = item("show");
    const s = fakeServer({
      "GET /search": { ...empty, movies: [movie], episodes: [ep], shows: [show] },
      [`GET ${STATES}/${movie.id}`]: state(movie.id, { positionMs: 50 * 60000, watchStep: 50 }),
      [`GET ${STATES}/${ep.id}`]: state(ep.id, { watched: true }),
      [`GET ${PROGRESS}/${show.id}`]: {
        showId: show.id,
        seasons: 1,
        episodes: 4,
        unwatched: 4,
        inProgress: false,
      },
    });
    const { ctx, seen } = overlapping(s);
    const hits = await search(ctx, "spr", none);
    expect(s.to("/search")[0].query.get("q")).toBe("spr");
    expect(s.to("/search")[0].query.get("limit")).toBe("20");
    // Only the hits' own states, all asked for before any answers; never the profile's history.
    expect(s.calls).toHaveLength(4);
    expect(seen.most).toBe(3);
    expect(hits.movies).toEqual([
      {
        id: movie.id,
        kind: "movie",
        title: movie.parsedTitle,
        line: "1h 40m · 2021",
        art: "/p",
        step: 50,
        progress: 0.5,
      },
    ]);
    // Episodes before shows, as on Vega.
    expect(hits.tv?.map((h) => [h.id, h.step])).toEqual([
      [ep.id, 100],
      [show.id, 0],
    ]);
    expect(hits.tv?.[0].line).toBe("30m · The Show");
  });

  it("leaves out a match of a kind a newer server adds", async () => {
    const movie = item("movie");
    const s = fakeServer({
      "GET /search": { ...empty, movies: [movie, item("hologram" as "movie")] },
      [`GET ${STATES}/${movie.id}`]: notFound,
    });
    expect((await search(s.ctx, "spr", none)).movies?.map((h) => h.id)).toEqual([movie.id]);
  });

  it("leaves out sections with no match and leaves a show the progress omits unmarked", async () => {
    const show = item("show");
    const s = fakeServer({
      "GET /search": { ...empty, shows: [show] },
      [`GET ${PROGRESS}/${show.id}`]: notFound,
      [`GET ${PROGRESS}`]: page([]),
    });
    const hits = await search(s.ctx, "x", none);
    expect(Object.keys(hits)).toEqual(["tv"]);
    expect(hits.tv?.[0]).toMatchObject({ step: 100, line: "" });
    expect(s.calls.filter((c) => c.path.startsWith(STATES))).toHaveLength(0);
  });

  it("marks a show from every show's progress on a server without one show's", async () => {
    const show = item("show");
    const s = fakeServer({
      "GET /search": { ...empty, shows: [show] },
      [`GET ${PROGRESS}`]: page([
        { showId: show.id, seasons: 2, episodes: 4, unwatched: 2, inProgress: false },
      ]),
    });
    expect((await search(s.ctx, "x", none)).tv?.[0]).toMatchObject({ step: 50, line: "2 seasons" });
  });

  it("draws a hit unmarked and reports when its mark can't be read", async () => {
    const movie = item("movie");
    const read = item("movie");
    const show = item("show");
    const s = fakeServer({
      "GET /search": { ...empty, movies: [movie, read], shows: [show] },
      [`GET ${STATES}/${movie.id}`]: () => json({ message: "boom" }, 500),
      [`GET ${STATES}/${read.id}`]: notFound,
      [`GET ${PROGRESS}/${show.id}`]: () => json({ message: "boom" }, 503),
    });
    const report = vi.fn();
    const hits = await search(s.ctx, "x", report);
    const [failed, unread] = hits.movies!;
    expect(failed).toMatchObject({ id: movie.id });
    expect([failed.step, failed.progress]).toEqual([undefined, undefined]);
    expect(unread).toMatchObject({ id: read.id, step: 0 });
    expect(hits.tv?.[0]).toMatchObject({ id: show.id, step: 100, line: "" });
    expect(report.mock.calls).toEqual([
      ["search.marks", expect.objectContaining({ status: 500 })],
      ["search.marks", expect.objectContaining({ status: 503 })],
    ]);
  });
});

describe("queryOf", () => {
  it("trims the text and holds it to the server's limit", () => {
    expect(queryOf("  dune  ")).toBe("dune");
    expect(queryOf("   ")).toBe("");
    expect(queryOf("a".repeat(250))).toHaveLength(200);
  });
});

describe("touches", () => {
  const hit = (id: string, kind: "movie" | "show" | "episode") => ({
    id,
    kind,
    title: id,
    line: "",
  });
  const movies: Hits = { movies: [hit("m", "movie")], tv: [hit("e", "episode")] };
  const withShow: Hits = { movies: [hit("m", "movie")], tv: [hit("s", "show")] };

  it("is true for no results to judge by, and for an empty batch", () => {
    expect(touches(undefined, [{ id: "x" }])).toBe(true);
    expect(touches(movies, [])).toBe(true);
  });

  it("is true for a change naming a hit or its show, false for an unrelated one", () => {
    expect(touches(movies, [{ id: "x" }, { id: "e" }])).toBe(true);
    expect(touches(movies, [{ id: "x", showId: "s" }])).toBe(false);
    expect(touches(withShow, [{ id: "x", showId: "s" }])).toBe(true);
    expect(touches(withShow, [{ id: "x", showId: "other" }])).toBe(false);
    expect(touches(movies, [{ id: "x" }])).toBe(false);
  });

  it("is true for a change naming no show when a show is among the hits", () => {
    expect(touches(withShow, [{ id: "x" }])).toBe(true);
  });

  it("takes as any show's only a change naming neither a hit nor a show, with a show among the hits", () => {
    expect(anyShow(withShow, { id: "x" })).toBe(true);
    expect(anyShow(withShow, { id: "m" })).toBe(false);
    expect(anyShow(withShow, { id: "x", showId: "s" })).toBe(false);
    expect(anyShow(movies, { id: "x" })).toBe(false);
    expect(anyShow(undefined, { id: "x" })).toBe(false);
  });
});

describe("SearchScreen", () => {
  it("searches as typed, opens a match and plays one alone", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const s = await browsing({
      "GET /search": { ...empty, movies: [movie] },
      [`GET ${STATES}/${movie.id}`]: notFound,
    });
    const { pushes } = renderScreen(s.model, createElement(SearchScreen, { params: {} }));
    fireEvent.change(screen.getByRole("textbox", { name: "Search" }), { target: { value: "spr" } });
    await screen.findByText("Sprite Fright", undefined, { timeout: 2000 });
    expect(screen.getByText("Movies")).toBeTruthy();
    // The marker is set in an effect, which may run after the results are drawn.
    await waitFor(() => expect(document.documentElement.dataset.ready).toBe("search spr"));
    fireEvent.click(screen.getByRole("button", { name: /^Sprite Fright(,|$)/ }));
    expect(pushes).toEqual([{ route: "detail", params: { id: movie.id } }]);
  });

  it("says when nothing matches", async () => {
    const s = await browsing({ "GET /search": empty });
    renderScreen(s.model, createElement(SearchScreen, { params: {} }));
    fireEvent.change(screen.getByRole("textbox", { name: "Search" }), { target: { value: "zzz" } });
    await screen.findByText("Nothing matches “zzz”.", undefined, { timeout: 2000 });
  });

  it("asks again for a query it answered earlier when a later search failed", async () => {
    const movie = item("movie", { parsedTitle: "Alpha Centauri" });
    const s = await browsing({
      "GET /search": (c) =>
        c.query.get("q") === "abc" ? json({ message: "boom" }, 500) : { ...empty, movies: [movie] },
      [`GET ${STATES}/${movie.id}`]: notFound,
    });
    renderScreen(s.model, createElement(SearchScreen, { params: {} }));
    const field = screen.getByRole("textbox", { name: "Search" });
    fireEvent.change(field, { target: { value: "ab" } });
    await screen.findByText("Alpha Centauri", undefined, { timeout: 2000 });
    fireEvent.change(field, { target: { value: "abc" } });
    await screen.findByText(UNAVAILABLE, undefined, { timeout: 2000 });
    fireEvent.change(field, { target: { value: "ab" } });
    await screen.findByText("Alpha Centauri", undefined, { timeout: 2000 });
  });

  it("shows a kept answer at once and refreshes it, and again when a title changes", async () => {
    const movie = item("movie", { parsedTitle: "Beta Hydri" });
    let asked = 0;
    const s = await browsing({
      "GET /search": () => ({
        ...empty,
        movies: [{ ...movie, parsedTitle: `Beta Hydri ${++asked}` }],
      }),
      [`GET ${STATES}/${movie.id}`]: notFound,
    });
    renderScreen(s.model, createElement(SearchScreen, { params: {} }));
    fireEvent.change(screen.getByRole("textbox", { name: "Search" }), {
      target: { value: "beta" },
    });
    await screen.findByText("Beta Hydri 1", undefined, { timeout: 2000 });
    cleanup();
    renderScreen(s.model, createElement(SearchScreen, { params: {} }));
    expect(screen.getByText("Beta Hydri 1")).toBeTruthy();
    await screen.findByText("Beta Hydri 2", undefined, { timeout: 2000 });
    act(() => s.model.announce({ id: movie.id }));
    await screen.findByText("Beta Hydri 3", undefined, { timeout: 2000 });
  });

  it("asks again for an episode named without its show at most once a minute, with a show among its hits", async () => {
    const show = item("show", { parsedTitle: "Delta Pavonis" });
    const s = await browsing({
      "GET /search": { ...empty, shows: [show] },
      [`GET ${PROGRESS}/${show.id}`]: {
        showId: show.id,
        seasons: 1,
        episodes: 2,
        unwatched: 2,
        inProgress: false,
      },
    });
    renderScreen(s.model, createElement(SearchScreen, { params: {} }));
    fireEvent.change(screen.getByRole("textbox", { name: "Search" }), {
      target: { value: "delta" },
    });
    await screen.findByText("Delta Pavonis", undefined, { timeout: 2000 });
    act(() => s.model.announce({ id: "an-episode" }));
    await new Promise((r) => setTimeout(r, 500));
    expect(s.to("/search")).toHaveLength(1);
    onTestFinished(() => void vi.useRealTimers());
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(Date.now() + AGGREGATE_MS);
    act(() => s.model.announce({ id: "another-episode" }));
    await waitFor(() => expect(s.to("/search")).toHaveLength(2), { timeout: 2000 });
  });

  it("keeps its answer for a change that names none of its hits", async () => {
    const movie = item("movie", { parsedTitle: "Gamma Crucis" });
    const s = await browsing({
      "GET /search": { ...empty, movies: [movie] },
      [`GET ${STATES}/${movie.id}`]: notFound,
    });
    renderScreen(s.model, createElement(SearchScreen, { params: {} }));
    fireEvent.change(screen.getByRole("textbox", { name: "Search" }), {
      target: { value: "gamma" },
    });
    await screen.findByText("Gamma Crucis", undefined, { timeout: 2000 });
    const asked = s.calls.length;
    act(() => s.model.announce({ id: "unrelated" }));
    await new Promise((r) => setTimeout(r, 500));
    expect(s.calls).toHaveLength(asked);
  });
});
