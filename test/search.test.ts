import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { createElement } from "react";
import { afterEach, describe, expect, it } from "vitest";
import { queryOf, search } from "../src/shared/app/search";
import { SearchScreen } from "../src/xbox/screens/search";
import {
  PROFILE,
  browsing,
  fakeServer,
  item,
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

describe("search", () => {
  it("asks the server for q and marks each title by the profile's states", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 100 };
    const movie = item("movie", { parsedYear: 2021, metadata: meta, posterUrl: "/p" });
    const ep = item("episode", {
      showTitle: "The Show",
      metadata: { ...meta, runtimeMinutes: 30 },
    });
    const show = item("show");
    const s = fakeServer({
      "GET /search": { ...empty, movies: [movie], episodes: [ep], shows: [show] },
      [`GET /profiles/${PROFILE}/watch-state`]: page([
        state(movie.id, { positionMs: 50 * 60000, watchStep: 50 }),
        state(ep.id, { watched: true }),
      ]),
      [`GET /profiles/${PROFILE}/show-progress`]: page([
        { showId: show.id, seasons: 1, episodes: 4, unwatched: 4, inProgress: false },
      ]),
    });
    const hits = await search(s.ctx, "spr");
    expect(s.to("/search")[0].query.get("q")).toBe("spr");
    expect(s.to("/search")[0].query.get("limit")).toBe("20");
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
      [`GET /profiles/${PROFILE}/watch-state`]: page([]),
    });
    expect((await search(s.ctx, "spr")).movies?.map((h) => h.id)).toEqual([movie.id]);
  });

  it("leaves out sections with no match and reads no states it does not need", async () => {
    const show = item("show");
    const s = fakeServer({
      "GET /search": { ...empty, shows: [show] },
      [`GET /profiles/${PROFILE}/show-progress`]: page([]),
    });
    const hits = await search(s.ctx, "x");
    expect(Object.keys(hits)).toEqual(["tv"]);
    // A show the progress omits is left unmarked.
    expect(hits.tv?.[0].step).toBe(100);
    expect(s.to(`/profiles/${PROFILE}/watch-state`)).toHaveLength(0);
  });
});

describe("queryOf", () => {
  it("trims the text and holds it to the server's limit", () => {
    expect(queryOf("  dune  ")).toBe("dune");
    expect(queryOf("   ")).toBe("");
    expect(queryOf("a".repeat(250))).toHaveLength(200);
  });
});

describe("SearchScreen", () => {
  afterEach(cleanup);

  it("searches as typed, opens a match and plays one alone", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const s = await browsing({
      "GET /search": { ...empty, movies: [movie] },
      [`GET /profiles/${PROFILE}/watch-state`]: page([]),
      [`GET /profiles/${PROFILE}/watch-state/${movie.id}`]: notFound,
    });
    const { pushes } = renderScreen(s.model, createElement(SearchScreen, { params: {} }));
    fireEvent.change(screen.getByLabelText("Search"), { target: { value: "spr" } });
    await screen.findByText("Sprite Fright", undefined, { timeout: 2000 });
    expect(screen.getByText("Movies")).toBeTruthy();
    // The marker is set in an effect, which may run after the results are drawn.
    await waitFor(() => expect(document.documentElement.dataset.ready).toBe("search spr"));
    fireEvent.click(screen.getByRole("button", { name: "Sprite Fright" }));
    expect(pushes).toEqual([{ route: "detail", params: { id: movie.id } }]);
  });

  it("says when nothing matches", async () => {
    const s = await browsing({ "GET /search": empty });
    renderScreen(s.model, createElement(SearchScreen, { params: {} }));
    fireEvent.change(screen.getByLabelText("Search"), { target: { value: "zzz" } });
    await screen.findByText("Nothing matches “zzz”.", undefined, { timeout: 2000 });
  });
});
