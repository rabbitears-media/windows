import { cleanup, fireEvent, screen } from "@testing-library/react";
import { createElement } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { caption, grid, loadTitles, type Title } from "../src/shared/app/library";
import { LibraryScreen } from "../src/xbox/screens/library";
import { PROFILE, browsing, fakeServer, item, page, renderScreen, state } from "./support";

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
    const [a, b, c] = await loadTitles(s.ctx, "movie");
    expect(s.to("/items")[0].query.get("kind")).toBe("movie");
    expect(s.to(`/profiles/${PROFILE}/watch-state`)[0].query.has("parentId")).toBe(false);
    expect(s.to(`/profiles/${PROFILE}/show-progress`)).toHaveLength(0);
    expect(a).toMatchObject({ title: "Started", line: "1h 40m · 2001", step: 25, unwatched: 1 });
    expect(a.progress).toBeCloseTo(0.25);
    expect(b).toMatchObject({ year: 1999, step: 100, unwatched: 0, progress: undefined });
    expect(b.lastPlayedAt).toBe(Date.parse("2026-02-01T00:00:00Z"));
    expect(c).toMatchObject({ step: 0, unwatched: 1, sortTitle: "fresh" });
  });

  it("leaves out an item of a kind a newer server adds", async () => {
    const movie = item("movie");
    const s = fakeServer({
      "GET /items": page([movie, item("hologram" as "movie")]),
      [`GET /profiles/${PROFILE}/watch-state`]: page([]),
    });
    expect((await loadTitles(s.ctx, "movie")).map((t) => t.id)).toEqual([movie.id]);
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
    const [a, b] = await loadTitles(s.ctx, "show");
    expect(s.to("/items")[0].query.get("kind")).toBe("show");
    expect(s.to(`/profiles/${PROFILE}/watch-state`)).toHaveLength(0);
    expect(a).toMatchObject({ step: 30, unwatched: 7, line: "2 seasons" });
    expect(b).toMatchObject({ step: 100, unwatched: 0 });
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
  afterEach(cleanup);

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
    const tiles = () => screen.getAllByRole("button").map((b) => b.getAttribute("aria-label"));
    expect(tiles().filter((t) => t === "Zed" || t === "Alpha")).toEqual(["Zed", "Alpha"]);
    fireEvent.click(screen.getByRole("button", { name: "Sort: Recently added" }));
    fireEvent.click(screen.getByRole("button", { name: "Title" }));
    expect(tiles().filter((t) => t === "Zed" || t === "Alpha")).toEqual(["Alpha", "Zed"]);
    fireEvent.click(screen.getByRole("button", { name: "Unwatched: Off" }));
    expect(screen.getByText("1 of 2 movies")).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Zed" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Alpha" }));
    expect(pushes).toEqual([{ route: "detail", params: { id: alpha.id } }]);
  });
});
