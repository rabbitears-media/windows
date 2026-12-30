import { SEARCH_DEBOUNCE_MS } from "@rabbit-ears/core/copy";
import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import type { ReactElement } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { NavContext, type Nav } from "../src/desktop/nav";
import { DetailPage } from "../src/desktop/screens/detail";
import { HomePage } from "../src/desktop/screens/home";
import { LibraryPage } from "../src/desktop/screens/library";
import { SearchPage } from "../src/desktop/screens/search";
import type { AppModel } from "../src/shared/app/model";
import { ModelProvider } from "../src/shared/ui/model-context";
import { PROFILE, browsing, item, notFound, page, state } from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;

function show(model: AppModel, ui: ReactElement) {
  const pushes: { route: string; params: Record<string, string> }[] = [];
  const nav: Nav = {
    push: (route, params = {}) => pushes.push({ route, params }),
    back: () => pushes.push({ route: "back", params: {} }),
    section: () => {},
  };
  render(
    <ModelProvider model={model}>
      <NavContext.Provider value={nav}>{ui}</NavContext.Provider>
    </ModelProvider>,
  );
  return { pushes };
}

afterEach(cleanup);

describe("HomePage", () => {
  it("opens a card's details on click and plays it as its page's Resume would", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const { model } = await browsing({
      [`GET /profiles/${PROFILE}/home`]: {
        rows: [{ kind: "recently_added", entries: [{ item: movie }] }],
      },
      [`GET ${STATES}/${movie.id}`]: state(movie.id, { positionMs: 60_000 }),
    });
    const { pushes } = show(model, <HomePage params={{}} />);
    expect(await screen.findByText("Recently added")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Sprite Fright" }));
    expect(pushes).toEqual([{ route: "detail", params: { id: movie.id } }]);
    fireEvent.click(screen.getByRole("button", { name: "Play Sprite Fright" }));
    // In progress: no position, so the player resumes from the watch state.
    await waitFor(() => expect(pushes[1]).toEqual({ route: "player", params: { id: movie.id } }));
  });

  it("resumes the title in progress from the hero, from where it was", async () => {
    const movie = item("movie", {
      parsedTitle: "Charge",
      metadata: { provider: "tmdb", status: "matched", runtimeMinutes: 10 },
    });
    const { model } = await browsing({
      [`GET /profiles/${PROFILE}/home`]: {
        rows: [
          {
            kind: "continue_watching",
            entries: [{ item: movie, watchState: state(movie.id, { positionMs: 120_000 }) }],
          },
        ],
      },
    });
    const { pushes } = show(model, <HomePage params={{}} />);
    fireEvent.click(await screen.findByRole("button", { name: "Resume" }));
    expect(pushes).toEqual([{ route: "player", params: { id: movie.id } }]);
    fireEvent.click(screen.getByRole("button", { name: "Details" }));
    expect(pushes[1]).toEqual({ route: "detail", params: { id: movie.id } });
  });
});

describe("LibraryPage", () => {
  it("lists the titles in the chosen sort, with the caption and the Unwatched filter", async () => {
    const a = item("movie", { parsedTitle: "Alpha", addedAt: "2026-01-01T00:00:00Z" });
    const b = item("movie", { parsedTitle: "Bravo", addedAt: "2026-02-01T00:00:00Z" });
    const { model } = await browsing({
      "GET /items": page([a, b]),
      [`GET ${STATES}`]: page([state(b.id, { watched: true })]),
    });
    show(model, <LibraryPage params={{ library: "movies" }} />);
    const names = () =>
      screen
        .getAllByRole("button", { name: /^(Alpha|Bravo)$/ })
        .map((e) => e.getAttribute("aria-label"));
    await screen.findByText("2 movies");
    expect(names()).toEqual(["Bravo", "Alpha"]);
    fireEvent.change(screen.getByRole("combobox", { name: "Sort by" }), {
      target: { value: "title" },
    });
    expect(names()).toEqual(["Alpha", "Bravo"]);
    fireEvent.click(screen.getByRole("button", { name: "Unwatched" }));
    expect(names()).toEqual(["Alpha"]);
    expect(screen.getByText("1 of 2 movies")).toBeTruthy();
  });

  it("starts another sort in its default direction", async () => {
    const a = item("show", { parsedTitle: "Alpha", addedAt: "2026-01-01T00:00:00Z" });
    const b = item("show", { parsedTitle: "Bravo", addedAt: "2026-02-01T00:00:00Z" });
    const { model } = await browsing({
      "GET /items": page([a, b]),
      [`GET /profiles/${PROFILE}/show-progress`]: page([]),
    });
    show(model, <LibraryPage params={{ library: "tv" }} />);
    const names = () =>
      screen
        .getAllByRole("button", { name: /^(Alpha|Bravo)$/ })
        .map((e) => e.getAttribute("aria-label"));
    await screen.findByText("2 shows");
    fireEvent.click(screen.getByRole("button", { name: "Default order" }));
    expect(names()).toEqual(["Alpha", "Bravo"]);
    fireEvent.change(screen.getByRole("combobox", { name: "Sort by" }), {
      target: { value: "title" },
    });
    expect(names()).toEqual(["Alpha", "Bravo"]);
    expect(screen.getByRole("button", { name: "Default order" })).toBeTruthy();
  });
});

describe("DetailPage", () => {
  it("plays from the start a movie not begun, and marks it watched", async () => {
    const movie = item("movie", {
      parsedTitle: "Sprite Fright",
      metadata: { provider: "tmdb", status: "matched", runtimeMinutes: 10 },
    });
    let marked: unknown;
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
      [`PUT ${STATES}/batch`]: (c) => ((marked = c.body), null),
    });
    const { pushes } = show(model, <DetailPage params={{ id: movie.id }} />);
    fireEvent.click(await screen.findByRole("button", { name: "Play" }));
    expect(pushes).toEqual([{ route: "player", params: { id: movie.id, positionMs: "0" } }]);
    fireEvent.click(screen.getByRole("button", { name: "Mark as watched" }));
    await waitFor(() => expect(marked).toEqual({ itemIds: [movie.id], watched: true }));
  });
});

describe("DetailPage editions", () => {
  it("resumes and starts over a movie in the edition its position was saved in", async () => {
    const movie = item("movie", {
      parsedTitle: "Sprite Fright",
      editions: [
        { id: "e1", name: "Theatrical", isDefault: true, copies: [] },
        { id: "e2", name: "Extended", isDefault: false, copies: [] },
      ],
    });
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: state(movie.id, { positionMs: 60_000, editionId: "e2" }),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
    });
    const { pushes } = show(model, <DetailPage params={{ id: movie.id }} />);
    fireEvent.click(await screen.findByRole("button", { name: "Resume" }));
    fireEvent.click(screen.getByRole("button", { name: "Start over" }));
    expect(pushes).toEqual([
      { route: "player", params: { id: movie.id, edition: "e2" } },
      { route: "player", params: { id: movie.id, positionMs: "0", edition: "e2" } },
    ]);
  });
});

describe("DetailPage playability", () => {
  it("says how this device would play the title, as the Mac's detail page does", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    let asked: unknown;
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
      [`POST /items/${movie.id}/playability`]: (c) => (
        (asked = c.body),
        {
          verdict: "remux",
          negotiated: { verdict: "remux", width: 1920, height: 1080, bitrate: 8e6 },
        }
      ),
    });
    show(model, <DetailPage params={{ id: movie.id }} />);
    expect(await screen.findByText("Remux on this device")).toBeTruthy();
    expect(Object.keys(asked as object).sort()).toEqual([
      "audioRoute",
      "decoder",
      "display",
      "network",
    ]);
  });
});

describe("SearchPage", () => {
  it("groups the matches and plays one alone", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const show_ = item("show", { parsedTitle: "Spring" });
    const { model } = await browsing({
      "GET /search": {
        movies: [movie],
        shows: [show_],
        episodes: [],
        people: [],
        artists: [],
        albums: [],
        songs: [],
        channels: [],
        videos: [],
      },
      [`GET /profiles/${PROFILE}/show-progress`]: page([]),
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
    });
    const { pushes } = show(model, <SearchPage params={{ q: "spr" }} />);
    expect(await screen.findByText("Movies")).toBeTruthy();
    expect(screen.getByText("TV")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Play Sprite Fright" }));
    await waitFor(() =>
      expect(pushes).toEqual([
        { route: "player", params: { id: movie.id, positionMs: "0", alone: "1" } },
      ]),
    );
  });

  it("asks the server only after the shared debounce", async () => {
    const { model, to } = await browsing({
      "GET /search": {
        movies: [],
        shows: [],
        episodes: [],
        people: [],
        artists: [],
        albums: [],
        songs: [],
        channels: [],
        videos: [],
      },
    });
    vi.useFakeTimers();
    try {
      show(model, <SearchPage params={{ q: "spr" }} />);
      await vi.advanceTimersByTimeAsync(SEARCH_DEBOUNCE_MS - 1);
      expect(to("/search")).toHaveLength(0);
      await vi.advanceTimersByTimeAsync(1);
      expect(to("/search")).toHaveLength(1);
    } finally {
      vi.useRealTimers();
    }
  });

  it("asks again once a title is marked or played", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const { model, to } = await browsing({
      "GET /search": {
        movies: [movie],
        shows: [],
        episodes: [],
        people: [],
        artists: [],
        albums: [],
        songs: [],
        channels: [],
        videos: [],
      },
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
    });
    show(model, <SearchPage params={{ q: "spr" }} />);
    await screen.findByText("Movies");
    expect(to("/search")).toHaveLength(1);
    act(() => model.announce({ id: movie.id }));
    await waitFor(() => expect(to("/search")).toHaveLength(2));
  });
});
