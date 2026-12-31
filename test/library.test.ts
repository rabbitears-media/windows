import { SpatialNavigation, setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { act, fireEvent, screen, waitFor } from "@testing-library/react";
import { createElement } from "react";
import { describe, expect, it, onTestFinished, vi } from "vitest";
import {
  anyShow,
  caption,
  choices,
  grid,
  loadTitles,
  patch,
  reread,
  type Title,
} from "../src/shared/app/library";
import { AGGREGATE_MS } from "../src/shared/ui/shown";
import { LibraryScreen } from "../src/xbox/screens/library";
import {
  PROFILE,
  browsing,
  fakeServer,
  item,
  json,
  page,
  renderScreen,
  state,
  stubGrid,
} from "./support";

const none = () => {};

describe("loadTitles", () => {
  it("lists movies with their own watch states", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 100 };
    const started = item("movie", { parsedYear: 2001, metadata: { ...meta, title: "Started" } });
    const watched = item("movie", { metadata: { ...meta, releaseDate: "1999-05-01" } });
    const fresh = item("movie", { sortTitle: "fresh" });
    const s = fakeServer({
      "GET /items": page([started, watched, fresh]),
      [`GET /profiles/${PROFILE}/watch-state`]: page([
        state(started.id, { positionMs: 25 * 60000, watchStep: 25 }),
        state(watched.id, { watched: true, lastPlayedAt: "2026-02-01T00:00:00Z" }),
      ]),
    });
    const [a, b, c] = await loadTitles(s.ctx, "movie", none);
    expect(s.to("/items")[0].query.get("kind")).toBe("movie");
    expect(s.to(`/profiles/${PROFILE}/watch-state`)[0].query.has("parentId")).toBe(false);
    expect(s.to(`/profiles/${PROFILE}/show-progress`)).toHaveLength(0);
    expect(a).toMatchObject({ title: "Started", line: "1h 40m · 2001", step: 25, unwatched: 1 });
    expect(a.progress).toBeCloseTo(0.25);
    expect(b).toMatchObject({ year: 1999, step: 100, unwatched: 0, progress: undefined });
    expect(b.lastPlayedAt).toBe(Date.parse("2026-02-01T00:00:00Z"));
    expect(c).toMatchObject({ step: 0, unwatched: 1, sortTitle: "fresh" });
  });

  it("asks only for movies' watch states of a server that filters them, else for all", async () => {
    const movie = item("movie");
    const routes = {
      "GET /items": page([movie]),
      [`GET /profiles/${PROFILE}/watch-state`]: page([state(movie.id, { watched: true })]),
    };
    const old = fakeServer(routes);
    expect((await loadTitles(old.ctx, "movie", none))[0].unwatched).toBe(0);
    expect(old.to(`/profiles/${PROFILE}/watch-state`)[0].query.has("kind")).toBe(false);
    const s = fakeServer(routes);
    const ctx = { ...s.ctx, health: { features: ["watch-state-filters"] } };
    expect((await loadTitles(ctx, "movie", none))[0].unwatched).toBe(0);
    expect(s.to(`/profiles/${PROFILE}/watch-state`)[0].query.get("kind")).toBe("movie");
  });

  it("leaves out an item of a kind a newer server adds", async () => {
    const movie = item("movie");
    const s = fakeServer({
      "GET /items": page([movie, item("hologram" as "movie")]),
      [`GET /profiles/${PROFILE}/watch-state`]: page([]),
    });
    expect((await loadTitles(s.ctx, "movie", none)).map((t) => t.id)).toEqual([movie.id]);
  });

  it("lists shows by their progress, leaving one it omits unmarked", async () => {
    const begun = item("show");
    const hidden = item("show");
    const s = fakeServer({
      "GET /items": page([begun, hidden]),
      [`GET /profiles/${PROFILE}/show-progress`]: page([
        { showId: begun.id, seasons: 2, episodes: 10, unwatched: 7, inProgress: true },
      ]),
    });
    const [a, b] = await loadTitles(s.ctx, "show", none);
    expect(s.to("/items")[0].query.get("kind")).toBe("show");
    expect(s.to(`/profiles/${PROFILE}/watch-state`)).toHaveLength(0);
    expect(a).toMatchObject({ step: 30, unwatched: 7, line: "2 seasons" });
    expect(b).toMatchObject({ step: 100, unwatched: 0 });
  });

  it("lists the titles unmarked, kept under Unwatched, and reports when their marks can't be read", async () => {
    const movie = item("movie");
    const show = item("show");
    const s = fakeServer({
      "GET /items": (c) => page([c.query.get("kind") === "show" ? show : movie]),
      [`GET /profiles/${PROFILE}/watch-state`]: () => json({ message: "boom" }, 500),
      [`GET /profiles/${PROFILE}/show-progress`]: () => json({ message: "boom" }, 503),
    });
    const report = vi.fn();
    const [a] = await loadTitles(s.ctx, "movie", report);
    const [b] = await loadTitles(s.ctx, "show", report);
    expect(a).toMatchObject({ id: movie.id, step: 100, unwatched: 1 });
    expect(b).toMatchObject({ id: show.id, step: 100, unwatched: 1, line: "" });
    expect([a.progress, a.lastPlayedAt, b.lastPlayedAt]).toEqual([undefined, undefined, undefined]);
    expect(report.mock.calls).toEqual([
      ["library.marks", expect.objectContaining({ status: 500 })],
      ["library.marks", expect.objectContaining({ status: 503 })],
    ]);
  });
});

describe("the model's viewer", () => {
  it("carries the server's health, so core reads use the features it lists", async () => {
    const { model } = await browsing({});
    expect(model.viewer.health).toMatchObject({ version: "0.63.0" });
  });
});

describe("reread", () => {
  const STATES = `/profiles/${PROFILE}/watch-state`;
  const PROGRESS = `/profiles/${PROFILE}/show-progress`;

  it("reads again only the watch state of a movie a change names", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 100 };
    const begun = item("movie", { metadata: meta });
    const other = item("movie", { metadata: meta });
    const s = fakeServer({
      "GET /items": page([begun, other]),
      [`GET ${STATES}`]: page([]),
      [`GET ${STATES}/${begun.id}`]: state(begun.id, { positionMs: 50 * 60000 }),
    });
    const titles = await loadTitles(s.ctx, "movie", none);
    s.calls.length = 0;
    const fresh = await reread(s.ctx, titles, [{ id: begun.id }, { id: "elsewhere" }]);
    expect(s.calls.map((c) => c.path)).toEqual([`${STATES}/${begun.id}`]);
    const [a, b] = patch(titles, fresh);
    expect(a).toMatchObject({ id: begun.id, unwatched: 1, progress: 0.5 });
    expect(b).toBe(titles[1]);
  });

  it("reads the whole list once, not each title, when a change names more movies than a few", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 100 };
    const movies = Array.from({ length: 12 }, () => item("movie", { metadata: meta }));
    const s = fakeServer({
      "GET /items": page(movies),
      [`GET ${STATES}`]: () => page([state(movies[3].id, { positionMs: 50 * 60000 })]),
    });
    const titles = await loadTitles(s.ctx, "movie", none);
    s.calls.length = 0;
    const fresh = await reread(
      s.ctx,
      titles,
      movies.slice(0, 11).map((m) => ({ id: m.id })),
    );
    expect(s.calls.map((c) => c.path)).toEqual([STATES]);
    expect(fresh.map((f) => f.id)).toEqual(movies.slice(0, 11).map((m) => m.id));
    expect(fresh[3]).toMatchObject({ unwatched: 1, progress: 0.5 });
    expect(fresh[4]).toMatchObject({ unwatched: 1, step: 0 });
  });

  it("reads every show's progress once, not each show's, when a change names more shows than a few", async () => {
    const shows = Array.from({ length: 12 }, () => item("show"));
    const done = { showId: shows[2].id, seasons: 1, episodes: 4, unwatched: 0, inProgress: false };
    const s = fakeServer({
      "GET /items": page(shows),
      [`GET ${PROGRESS}`]: () => page([done]),
    });
    const titles = await loadTitles(s.ctx, "show", none);
    s.calls.length = 0;
    const fresh = await reread(
      s.ctx,
      titles,
      shows.slice(0, 11).map((m) => ({ id: m.id })),
    );
    expect(s.calls.map((c) => c.path)).toEqual([PROGRESS]);
    expect(patch(titles, fresh)[2]).toMatchObject({ id: shows[2].id, unwatched: 0, step: 100 });
  });

  it("reads again one show's progress by its episode's show, or all of it from a server without one show's", async () => {
    const watched = item("show");
    const other = item("show");
    const done = { showId: watched.id, seasons: 2, episodes: 10, unwatched: 0, inProgress: false };
    const s = fakeServer({
      "GET /items": page([watched, other]),
      [`GET ${PROGRESS}`]: page([]),
      [`GET ${PROGRESS}/${watched.id}`]: done,
    });
    const titles = await loadTitles(s.ctx, "show", none);
    expect(titles[0]).toMatchObject({ step: 100, unwatched: 0 });
    s.calls.length = 0;
    const [fresh] = await reread(s.ctx, titles, [{ id: "an-episode", showId: watched.id }]);
    expect(s.calls.map((c) => c.path)).toEqual([`${PROGRESS}/${watched.id}`]);
    expect(fresh).toMatchObject({ id: watched.id, step: 100, unwatched: 0, line: titles[0].line });

    const old = fakeServer({
      [`GET ${PROGRESS}`]: page([{ ...done, showId: other.id, unwatched: 4 }]),
    });
    const [again] = await reread(old.ctx, titles, [{ id: other.id }]);
    expect(old.calls.map((c) => c.path)).toEqual([`${PROGRESS}/${other.id}`, PROGRESS]);
    expect(again).toMatchObject({ id: other.id, unwatched: 4, step: 60 });
  });

  it("reads every show's progress once for episodes named without their show, as another device's watch", async () => {
    const begun = item("show");
    const other = item("show");
    let progress = [{ showId: other.id, seasons: 1, episodes: 4, unwatched: 4, inProgress: false }];
    const s = fakeServer({
      "GET /items": page([begun, other]),
      [`GET ${PROGRESS}`]: () => page(progress),
    });
    const titles = await loadTitles(s.ctx, "show", none);
    progress = [
      { showId: begun.id, seasons: 1, episodes: 4, unwatched: 3, inProgress: true },
      progress[0],
    ];
    s.calls.length = 0;
    const fresh = await reread(s.ctx, titles, [{ id: "an-episode" }, { id: "another" }]);
    expect(s.calls.map((c) => c.path)).toEqual([PROGRESS]);
    expect(patch(titles, fresh)).toMatchObject([
      { id: begun.id, unwatched: 3, step: 25, line: titles[0].line },
      { id: other.id, unwatched: 4 },
    ]);
  });

  it("takes as any show's only a change naming neither a title held nor a show, on a tab of shows", () => {
    const shows = [t("a-show", { kind: "show" })];
    expect(anyShow(shows, { id: "an-episode" })).toBe(true);
    expect(anyShow(shows, { id: "a-show" })).toBe(false);
    expect(anyShow(shows, { id: "an-episode", showId: "a-show" })).toBe(false);
    expect(anyShow([t("a-movie", {})], { id: "an-episode" })).toBe(false);
  });

  it("puts each fresh title in place of the title of its id, keeping the rest", () => {
    const titles = [t("a", {}), t("b", {}), t("c", {})];
    const fresh = [t("c", { step: 100 }), t("a", { step: 50 })];
    expect(patch(titles, fresh)).toEqual([fresh[1], titles[1], fresh[0]]);
  });

  it("fails as one show's progress fails other than not found, reading no other show's", async () => {
    const show = t("a-show", { kind: "show" });
    const s = fakeServer({
      [`GET ${PROGRESS}/${show.id}`]: () => json({ message: "boom" }, 503),
      [`GET ${PROGRESS}`]: page([]),
    });
    await expect(reread(s.ctx, [show], [{ id: show.id }])).rejects.toMatchObject({ status: 503 });
    expect(s.calls.map((c) => c.path)).toEqual([`${PROGRESS}/${show.id}`]);
  });
});

const t = (id: string, o: Partial<Title>): Title => ({
  id,
  kind: "movie",
  title: id,
  sortTitle: id,
  addedAt: 0,
  line: "",
  unwatched: 1,
  step: 0,
  ...o,
});

describe("grid", () => {
  const titles = [
    t("a", { sortTitle: "Movie 10", addedAt: 3, year: 1990, lastPlayedAt: 5 }),
    t("b", { sortTitle: "Movie 9", addedAt: 1, unwatched: 0 }),
    t("c", { sortTitle: "movie 2", addedAt: 2, year: 2020, lastPlayedAt: 9 }),
  ];
  const ids = (x: Title[]) => x.map((i) => i.id);
  const off = { unwatched: false };

  it("puts the newest added first by default", () => {
    expect(ids(grid(titles, off, "added", false))).toEqual(["a", "c", "b"]);
    expect(ids(grid(titles, off, "added", true))).toEqual(["b", "c", "a"]);
  });

  it("orders titles naturally, ignoring case", () => {
    expect(ids(grid(titles, off, "title", false))).toEqual(["c", "b", "a"]);
  });

  it("orders titles by number and base letter, a tie by id, building no collator per comparison", () => {
    const compare = vi.spyOn(String.prototype, "localeCompare");
    const named = [
      t("z", { sortTitle: "cafe" }),
      t("y", { sortTitle: "Café" }),
      t("x", { sortTitle: "Émile 10" }),
      t("w", { sortTitle: "emile 9" }),
    ];
    expect(ids(grid(named, off, "title", false))).toEqual(["y", "z", "w", "x"]);
    expect(compare).not.toHaveBeenCalled();
    compare.mockRestore();
  });

  it("keeps a title without the sort's value last either way", () => {
    expect(ids(grid(titles, off, "released", false))).toEqual(["c", "a", "b"]);
    expect(ids(grid(titles, off, "released", true))).toEqual(["a", "c", "b"]);
    expect(ids(grid(titles, off, "watched", false))).toEqual(["c", "a", "b"]);
  });

  it("leaves watched titles out under Unwatched", () => {
    expect(ids(grid(titles, { unwatched: true }, "added", false))).toEqual(["a", "c"]);
  });
});

describe("caption", () => {
  it("counts the titles, and those shown of them while filtered", () => {
    expect(caption("movie", 12, 12, false)).toBe("12 movies");
    expect(caption("show", 1, 1, false)).toBe("1 show");
    expect(caption("movie", 12, 3, true)).toBe("3 of 12 movies");
  });
});

describe("LibraryScreen", () => {
  it("lists the movies, filters the unwatched and sorts by title", async () => {
    const zed = item("movie", { parsedTitle: "Zed", addedAt: "2026-03-01T00:00:00Z" });
    const alpha = item("movie", { parsedTitle: "Alpha", addedAt: "2026-01-01T00:00:00Z" });
    const s = await browsing({
      "GET /items": page([alpha, zed]),
      [`GET /profiles/${PROFILE}/watch-state`]: page([state(zed.id, { watched: true })]),
    });
    const { pushes } = renderScreen(
      s.model,
      createElement(LibraryScreen, { params: { library: "movies" } }),
    );
    await screen.findByText("2 movies");
    const tiles = () =>
      screen.getAllByRole("button").map((b) => b.getAttribute("aria-label")?.split(",")[0]);
    expect(tiles().filter((t) => t === "Zed" || t === "Alpha")).toEqual(["Zed", "Alpha"]);
    fireEvent.click(screen.getByRole("button", { name: "Sort: Recently added" }));
    fireEvent.click(screen.getByRole("button", { name: "Title" }));
    expect(tiles().filter((t) => t === "Zed" || t === "Alpha")).toEqual(["Alpha", "Zed"]);
    fireEvent.click(screen.getByRole("button", { name: "Unwatched: Off" }));
    expect(screen.getByText("1 of 2 movies")).toBeTruthy();
    expect(screen.queryByRole("button", { name: /^Zed(,|$)/ })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: /^Alpha(,|$)/ }));
    expect(pushes).toEqual([{ route: "detail", params: { id: alpha.id } }]);
  });

  it("reads every show's progress again for an episode named without its show at most once a minute", async () => {
    const PROGRESS = `/profiles/${PROFILE}/show-progress`;
    const show = item("show", { parsedTitle: "Alpha" });
    const s = await browsing({
      "GET /items": page([show]),
      [`GET ${PROGRESS}`]: page([]),
      [`GET ${PROGRESS}/${show.id}`]: {
        showId: show.id,
        seasons: 1,
        episodes: 2,
        unwatched: 2,
        inProgress: false,
      },
    });
    renderScreen(s.model, createElement(LibraryScreen, { params: { library: "tv" } }));
    await screen.findByText("1 show");
    act(() => s.model.announce({ id: "an-episode" }));
    act(() => s.model.announce({ id: "an-episode", showId: show.id }));
    await waitFor(() => expect(s.to(`${PROGRESS}/${show.id}`)).toHaveLength(1));
    expect(s.to(PROGRESS)).toHaveLength(1);
    onTestFinished(() => void vi.useRealTimers());
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(Date.now() + AGGREGATE_MS);
    act(() => s.model.announce({ id: "another-episode" }));
    await waitFor(() => expect(s.to(PROGRESS)).toHaveLength(2));
  });

  async function movies(count: number) {
    const all = Array.from({ length: count }, (_, i) => item("movie", { parsedTitle: `M${i}` }));
    const s = await browsing({
      "GET /items": page(all),
      [`GET /profiles/${PROFILE}/watch-state`]: page([]),
    });
    renderScreen(s.model, createElement(LibraryScreen, { params: { library: "movies" } }));
    await screen.findByRole("button", { name: /^M0(,|$)/ });
    return all;
  }

  it("keeps each tile as it was across the sort menu, a sort, a reversal and the filter", async () => {
    await movies(2);
    const first = screen.getByRole("button", { name: /^M0(,|$)/ });
    const updated = vi.spyOn(SpatialNavigation, "updateFocusable");
    try {
      fireEvent.click(screen.getByRole("button", { name: /^Sort: / }));
      fireEvent.click(screen.getByRole("button", { name: "Released" }));
      fireEvent.click(screen.getByRole("button", { name: /^Sort: / }));
      fireEvent.click(screen.getByRole("button", { name: "Reverse order" }));
      fireEvent.click(screen.getByRole("button", { name: /^Unwatched: / }));
      fireEvent.click(screen.getByRole("button", { name: /^Unwatched: / }));
      expect(screen.getByRole("button", { name: /^M0(,|$)/ })).toBe(first);
      const tiles = updated.mock.calls.filter(([, c]) => c.node?.classList.contains("tile"));
      expect(tiles).toEqual([]);
    } finally {
      updated.mockRestore();
    }
  });

  it("raises no error on Right from the last tile of a short last row", async () => {
    // Newest first, so M0 is the last of the 8: the second of the short row.
    const all = await movies(8);
    const lost: unknown[] = [];
    const record = (e: unknown) => void lost.push(e);
    process.on("unhandledRejection", record);
    try {
      await act(() => setFocus(`library-movie-${all[0].id}`));
      await waitFor(() =>
        expect(document.activeElement?.getAttribute("aria-label")).toMatch(/^M0(,|$)/),
      );
      await new Promise((r) => setTimeout(r, 100));
      await act(
        async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode: 39 })),
      );
      await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode: 39 })));
      await new Promise((r) => setTimeout(r, 100));
      expect(lost).toEqual([]);
    } finally {
      process.off("unhandledRejection", record);
    }
  });

  it("moves through the grid's six columns, measuring only the tiles it leaves and focuses", async () => {
    await movies(8);
    const tiles = [...document.querySelectorAll(".grid > .tile")];
    const focused = () => tiles.indexOf(document.querySelector(".tile.focused")!);
    await act(() => setFocus("library-movie-grid"));
    await waitFor(() => expect(focused()).toBe(0));
    let measured: Element[] = [];
    const width = vi
      .spyOn(HTMLElement.prototype, "offsetWidth", "get")
      .mockImplementation(function (this: HTMLElement) {
        if (this.classList.contains("tile")) measured.push(this);
        return 0;
      });
    const [left, up, right, down] = [37, 38, 39, 40];
    const steps = [
      [right, 1],
      [down, 7],
      [up, 1],
      [right, 2],
      [right, 3],
      [right, 4],
      // The nearest in the short row below.
      [down, 7],
      [left, 6],
      [up, 0],
    ];
    let at = 0;
    try {
      for (const [keyCode, to] of steps) {
        measured = [];
        // Past the keys' 80 ms throttle, and so past the 16 ms a measured layout lasts.
        await new Promise((r) => setTimeout(r, 100));
        await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode })));
        await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode })));
        await waitFor(() => expect(focused()).toBe(to));
        expect(measured.filter((m) => m !== tiles[at] && m !== tiles[to])).toEqual([]);
        at = to;
      }
    } finally {
      width.mockRestore();
    }
  });
});

describe("LibraryScreen's window", () => {
  // The 100 titles by title, the first 50 of them watched.
  async function hundred() {
    const all = Array.from({ length: 100 }, (_, i) =>
      item("movie", {
        parsedTitle: `M${String(i).padStart(3, "0")}`,
        addedAt: new Date(Date.UTC(2026, 0, 1) - i * 60_000).toISOString(),
      }),
    );
    // The choices the earlier tests kept for the profile.
    Object.assign(choices(PROFILE, "movie"), {
      sort: "title",
      reversed: false,
      filters: { unwatched: false },
    });
    const s = await browsing({
      "GET /items": () => page(all),
      [`GET /profiles/${PROFILE}/watch-state`]: page(
        all.slice(0, 50).map((m) => state(m.id, { watched: true })),
      ),
    });
    renderScreen(s.model, createElement(LibraryScreen, { params: { library: "movies" } }));
    const grid = await waitFor(() => {
      const g = document.querySelector<HTMLElement>(".grid");
      expect(g).toBeTruthy();
      return g!;
    });
    const filter = screen.getByRole("button", { name: "Unwatched: Off" });
    const names = () =>
      [...grid.querySelectorAll(".tile")].map((c) => c.getAttribute("aria-label")?.split(",")[0]);
    const pad = (name: "before" | "after") => grid.style.getPropertyValue(`--${name}`);
    return { model: s.model, all, grid, filter, names, pad };
  }
  const scroll = (grid: HTMLElement) => act(() => void fireEvent.scroll(grid));
  const key = (id: string) => `library-movie-${id}`;

  it("draws only the rows near the window, the rest left as their height", async () => {
    let top = 0;
    const undo = stubGrid(() => top);
    try {
      const { grid, filter, names, pad } = await hundred();
      await scroll(grid);
      // 240 px a row, 768 px of window and 3 rows past it: rows 0 to 6 of 17.
      expect(names()).toHaveLength(42);
      expect(names()[0]).toBe("M000");
      expect([pad("before"), pad("after")]).toEqual(["0px", `${10 * 240}px`]);

      top = 10 * 240;
      await scroll(grid);
      // Rows 7 to 16.
      expect(names()).toHaveLength(58);
      expect(names()[0]).toBe("M042");
      expect([pad("before"), pad("after")]).toEqual([`${7 * 240}px`, "0px"]);

      // The Unwatched filter leaves 50 titles, 9 rows, the window past the first 5 of them.
      top = 0;
      fireEvent.click(filter);
      await scroll(grid);
      expect(screen.getByText("50 of 100 movies")).toBeTruthy();
      expect(names()).toHaveLength(42);
      expect(names()[0]).toBe("M050");
      expect([pad("before"), pad("after")]).toEqual(["0px", `${2 * 240}px`]);
    } finally {
      undo();
    }
  });

  it("moves by index onto a row not drawn, and holds focus there once the window follows", async () => {
    let top = 0;
    const undo = stubGrid(() => top);
    try {
      const { all, grid, names } = await hundred();
      await scroll(grid);
      // The last row drawn, 6 titles from the end of the window.
      await act(() => setFocus(key(all[40].id)));
      await waitFor(() =>
        expect(document.activeElement?.getAttribute("aria-label")).toMatch(/^M040(,|$)/),
      );
      expect(names()).not.toContain("M046");
      await new Promise((r) => setTimeout(r, 100));
      await act(
        async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode: 40 })),
      );
      await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode: 40 })));
      await waitFor(() =>
        expect(document.activeElement?.getAttribute("aria-label")).toMatch(/^M046(,|$)/),
      );

      // The scroll the focus makes, which draws the rows about it.
      top = 5 * 240;
      await scroll(grid);
      expect(document.activeElement?.getAttribute("aria-label")).toMatch(/^M046(,|$)/);
      expect(names()).toHaveLength(60);
      expect(names()[0]).toBe("M012");
    } finally {
      undo();
    }
  });

  it("keeps its rows, and the tile focused drawn and focused, as a title above leaves", async () => {
    // Cut back, as a browser cuts a scroll, to the end of what the grid draws.
    let top = 0;
    const undo = stubGrid(() => {
      const g = document.querySelector<HTMLElement>(".grid")!;
      const px = (name: string) => parseFloat(g.style.getPropertyValue(name));
      const height = px("--before") + Math.ceil(g.children.length / 6) * 240 + px("--after");
      return (top = Math.min(top, height - 768));
    });
    try {
      const { model, all, grid, names } = await hundred();
      await scroll(grid);
      top = 12 * 240;
      await scroll(grid);
      // Rows 9 to 16 of 17.
      expect(names()[0]).toBe("M054");
      await act(() => setFocus(key(all[72].id)));
      const tile = await waitFor(() => {
        expect(document.activeElement?.getAttribute("aria-label")).toMatch(/^M072(,|$)/);
        return document.activeElement;
      });

      // A scan removes the first title, and the grid is read again.
      all.shift();
      act(() => model.announce());
      await waitFor(() => expect(names()[0]).toBe("M055"));
      expect(names()).toContain("M072");
      expect(document.activeElement).toBe(tile);
    } finally {
      undo();
    }
  });
});
