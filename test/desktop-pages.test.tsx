import { SEARCH_DEBOUNCE_MS } from "@rabbit-ears/core/copy";
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import type { ReactElement } from "react";
import { describe, expect, it, onTestFinished, vi } from "vitest";
import { NavContext, type Nav } from "../src/desktop/nav";
import { DetailPage } from "../src/desktop/screens/detail";
import { HomePage } from "../src/desktop/screens/home";
import { LibraryPage } from "../src/desktop/screens/library";
import { SearchPage } from "../src/desktop/screens/search";
import type { AppModel } from "../src/shared/app/model";
import { ModelProvider } from "../src/shared/ui/model-context";
import { AGGREGATE_MS } from "../src/shared/ui/shown";
import { PROFILE, browsing, item, json, notFound, page, state } from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;
const PROGRESS = `/profiles/${PROFILE}/show-progress`;

/** A minute on, as the clock reads. */
function aMinuteOn() {
  onTestFinished(() => void vi.useRealTimers());
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(Date.now() + AGGREGATE_MS);
}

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
    fireEvent.click(screen.getByRole("button", { name: "Unwatched Sprite Fright" }));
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
        .getAllByRole("button", { name: /^(Unwatched )?(Alpha|Bravo)$/ })
        .map((e) => e.textContent?.trim());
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
        .getAllByRole("button", { name: /^(Unwatched )?(Alpha|Bravo)$/ })
        .map((e) => e.textContent?.trim());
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

describe("LibraryPage of shows", () => {
  it("reads every show's progress again for an episode named without its show at most once a minute", async () => {
    const a = item("show", { parsedTitle: "Alpha" });
    const { model, to } = await browsing({
      "GET /items": page([a]),
      [`GET ${PROGRESS}`]: page([]),
      [`GET ${PROGRESS}/${a.id}`]: {
        showId: a.id,
        seasons: 1,
        episodes: 2,
        unwatched: 2,
        inProgress: false,
      },
    });
    show(model, <LibraryPage params={{ library: "tv" }} />);
    await screen.findByText("1 show");
    act(() => model.announce({ id: "an-episode" }));
    act(() => model.announce({ id: "an-episode", showId: a.id }));
    await waitFor(() => expect(to(`${PROGRESS}/${a.id}`)).toHaveLength(1));
    expect(to(PROGRESS)).toHaveLength(1);
    aMinuteOn();
    act(() => model.announce({ id: "another-episode" }));
    await waitFor(() => expect(to(PROGRESS)).toHaveLength(2));
  });
});

describe("Cards and rows", () => {
  const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 10 };

  it("names a card by its watch state, progress, title and line", async () => {
    const movie = item("movie", {
      parsedTitle: "Alpha",
      metadata: { ...meta, releaseDate: "2019-05-01" },
    });
    const { model } = await browsing({
      "GET /items": page([movie]),
      [`GET ${STATES}`]: page([state(movie.id, { positionMs: 4 * 60000 })]),
    });
    show(model, <LibraryPage params={{ library: "movies" }} />);
    expect(
      await screen.findByRole("button", {
        name: "40% watched 40 percent watched Alpha 10m · 2019",
      }),
    ).toBeTruthy();
  });

  it("names a row of the episodes by its line, marks, and the one Play plays", async () => {
    const season = item("season", { seasonNumber: 1 });
    const at = (n: number, title: string) =>
      item("episode", {
        parsedTitle: title,
        seasonNumber: 1,
        episodeNumber: n,
        parentId: season.id,
        metadata: { ...meta, overview: "It happens." },
      });
    const [one, two] = [at(1, "Charge"), at(2, "Finale")];
    const { model } = await browsing({
      [`GET /items/${season.id}`]: season,
      "GET /items": page([one, two]),
      [`GET ${STATES}`]: page([
        state(one.id, { watched: true }),
        state(two.id, { positionMs: 4 * 60000 }),
      ]),
    });
    show(model, <DetailPage params={{ id: season.id }} />);
    const episodes = await screen.findByRole("region", { name: "Episodes" });
    const open = (name: string) => within(episodes).getByRole("button", { name });
    expect(open("1. Charge 10m It happens.").getAttribute("aria-current")).toBeNull();
    const current = open("40% watched 40 percent watched 2. Finale 10m · 6m left It happens.");
    expect(current.getAttribute("aria-current")).toBe("true");
  });

  it("names a row of what is also in progress by its line and progress", async () => {
    const [a, b] = [
      item("movie", { parsedTitle: "Alpha", metadata: meta }),
      item("movie", { parsedTitle: "Bravo", metadata: meta }),
    ];
    const { model } = await browsing({
      [`GET /profiles/${PROFILE}/home`]: {
        rows: [
          {
            kind: "continue_watching",
            entries: [
              { item: a, watchState: state(a.id, { positionMs: 120_000 }) },
              { item: b, watchState: state(b.id, { positionMs: 300_000 }) },
            ],
          },
        ],
      },
    });
    show(model, <HomePage params={{}} />);
    const also = await screen.findByRole("region", { name: "Also in progress" });
    expect(
      within(also).getByRole("button", { name: "50% watched Bravo 5m left 50 percent watched" }),
    ).toBeTruthy();
  });
});

describe("LibraryPage's grid", () => {
  it("draws only the rows near the window, the rest left as their height", async () => {
    // In this order by title or by when added, the two sorts the other tests leave.
    const all = Array.from({ length: 100 }, (_, i) =>
      item("movie", {
        parsedTitle: `M${String(i).padStart(3, "0")}`,
        addedAt: new Date(Date.UTC(2026, 0, 1) - i * 60_000).toISOString(),
      }),
    );
    const { model } = await browsing({
      "GET /items": page(all),
      [`GET ${STATES}`]: page(all.slice(50).map((m) => state(m.id, { watched: true }))),
    });
    let top = 0;
    const style = window.getComputedStyle;
    const stubs = [
      vi.spyOn(window, "getComputedStyle").mockImplementation((e, p) =>
        e.classList.contains("grid")
          ? ({
              gridTemplateColumns: "120px 120px 120px 120px",
              rowGap: "16px",
            } as CSSStyleDeclaration)
          : style(e, p),
      ),
      vi.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockImplementation(function (
        this: HTMLElement,
      ) {
        return this.classList.contains("tile") ? 200 : 0;
      }),
      vi.spyOn(HTMLElement.prototype, "getBoundingClientRect").mockImplementation(function (
        this: HTMLElement,
      ) {
        return { top: this.classList.contains("grid") ? top : 0 } as DOMRect;
      }),
    ];
    try {
      show(model, <LibraryPage params={{ library: "movies" }} />);
      const filter = await screen.findByRole("button", { name: "Unwatched" });
      await screen.findByText(/^(50 of )?100 movies$/);
      if (filter.getAttribute("aria-pressed") === "true") fireEvent.click(filter);
      const grid = document.querySelector<HTMLElement>(".grid")!;
      const cards = () => [...grid.querySelectorAll(".tile-title")].map((c) => c.textContent);
      // 216 px a row, 768 px of window and 3 rows past it: rows 0 to 7 of 25.
      expect(cards()).toHaveLength(28);
      expect(cards()[0]).toBe("M000");
      expect(grid.style.paddingTop).toBe("0px");
      expect(grid.style.paddingBottom).toBe(`${18 * 216}px`);

      top = -10 * 216;
      act(() => void fireEvent.scroll(grid));
      // Rows 7 to 17.
      expect(cards()).toHaveLength(40);
      expect(cards()[0]).toBe("M028");
      expect(grid.style.paddingTop).toBe(`${7 * 216}px`);
      expect(grid.style.paddingBottom).toBe(`${8 * 216}px`);

      // Scrolled to the end, the window is past every card the filter leaves.
      top = -20 * 216;
      act(() => void fireEvent.scroll(grid));
      expect(cards()[0]).toBe("M068");
      top = -5 * 216;
      fireEvent.click(filter);
      // Rows 2 to 12 of 13.
      expect(cards()).toHaveLength(40);
      expect(cards()[0]).toBe("M008");
      expect(grid.style.paddingTop).toBe(`${2 * 216}px`);
      expect(grid.style.paddingBottom).toBe(`${1 * 216}px`);
    } finally {
      stubs.forEach((s) => s.mockRestore());
    }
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

  it("marks a title started on a server without its step by its share of the runtime", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 10 };
    const movie = item("movie", { metadata: meta });
    const season = item("season", { seasonNumber: 1 });
    const ep = item("episode", { seasonNumber: 1, parentId: season.id, metadata: meta });
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: state(movie.id, { positionMs: 3 * 60000 }),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
      [`GET /items/${season.id}`]: season,
      "GET /items": page([ep]),
      [`GET ${STATES}`]: page([state(ep.id, { positionMs: 4 * 60000 })]),
    });
    show(model, <DetailPage params={{ id: movie.id }} />);
    const mark = await screen.findByRole("button", { name: "Mark as watched" });
    expect(within(mark).getByLabelText("30% watched")).toBeTruthy();
    cleanup();
    show(model, <DetailPage params={{ id: season.id }} />);
    expect(await screen.findByRole("img", { name: "40% watched" })).toBeTruthy();
  });

  it("reads its title again after a change to anything", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const { model, to } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
    });
    show(model, <DetailPage params={{ id: movie.id }} />);
    await screen.findByRole("button", { name: "Play" });
    expect(to(`/items/${movie.id}`)).toHaveLength(1);
    act(() => model.announce());
    await waitFor(() => expect(to(`/items/${movie.id}`)).toHaveLength(2));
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

describe("DetailPage edition choice", () => {
  const cut = (name: string, isDefault: boolean, id: string) => ({
    id,
    name,
    isDefault,
    runtimeMs: 7_200_000,
    copies: [{ mediaFileId: `f-${id}`, quality: "1080p" }],
  });
  const file = (id: string, path: string) => ({
    id,
    path,
    sizeBytes: 1e9,
    tracks: [],
    chapters: [],
  });

  async function movieOf(saved?: { positionMs: number; editionId: string }) {
    const movie = item("movie", {
      parsedTitle: "Sprite Fright",
      editions: [cut("Theatrical", true, "e1"), cut("Extended", false, "e2")],
    });
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: saved ? state(movie.id, saved) : () => notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([
        file("f-e1", "/m/theatrical.mkv"),
        file("f-e2", "/m/extended.mkv"),
      ]),
    });
    return { movie, ...show(model, <DetailPage params={{ id: movie.id }} />) };
  }

  it("plays and starts over the edition picked, and shows its file", async () => {
    const { movie, pushes } = await movieOf();
    const picker = (await screen.findByRole("combobox", { name: "Edition" })) as HTMLSelectElement;
    expect(picker.value).toBe("e1");
    expect(screen.getByText(/theatrical\.mkv/)).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Play" }));
    fireEvent.change(picker, { target: { value: "e2" } });
    expect(screen.getByText(/extended\.mkv/)).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Play" }));
    expect(pushes).toEqual([
      { route: "player", params: { id: movie.id, positionMs: "0", edition: "e1" } },
      { route: "player", params: { id: movie.id, positionMs: "0", edition: "e2" } },
    ]);
  });

  it("offers Resume only for the edition the saved position belongs to", async () => {
    const { movie, pushes } = await movieOf({ positionMs: 60_000, editionId: "e2" });
    const picker = await screen.findByRole("combobox", { name: "Edition" });
    expect((picker as HTMLSelectElement).value).toBe("e2");
    expect(screen.getByRole("button", { name: "Resume" })).toBeTruthy();
    fireEvent.change(picker, { target: { value: "e1" } });
    expect(screen.queryByRole("button", { name: "Resume" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Start over" })).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Play" }));
    expect(pushes).toEqual([
      { route: "player", params: { id: movie.id, positionMs: "0", edition: "e1" } },
    ]);
  });

  it("offers no choice for a title of one edition", async () => {
    const movie = item("movie", {
      parsedTitle: "Sprite Fright",
      editions: [cut("Theatrical", true, "e1")],
    });
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
    });
    show(model, <DetailPage params={{ id: movie.id }} />);
    await screen.findByRole("button", { name: "Play" });
    expect(screen.queryByRole("combobox", { name: "Edition" })).toBeNull();
  });
});

describe("DetailPage audio choice", () => {
  const audio = (id: string, language: string, channels: number, isDefault: boolean) => ({
    id,
    streamIndex: 1,
    kind: "audio" as const,
    codec: "aac",
    language,
    channels,
    isDefault,
    forced: false,
    isForced: false,
  });

  async function movieOf(tracks: ReturnType<typeof audio>[]) {
    const movie = item("movie", {
      parsedTitle: "Sprite Fright",
      editions: [
        {
          id: "e1",
          name: "Theatrical",
          isDefault: true,
          copies: [{ mediaFileId: "f1", quality: "1080p" }],
        },
      ],
    });
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([
        { id: "f1", path: "/m/a.mkv", sizeBytes: 1e9, tracks, chapters: [] },
      ]),
    });
    return { movie, ...show(model, <DetailPage params={{ id: movie.id }} />) };
  }

  it("plays the audio track picked, the file's default shown until one is", async () => {
    const { movie, pushes } = await movieOf([
      audio("a1", "eng", 6, true),
      audio("a2", "fra", 2, false),
    ]);
    const picker = (await screen.findByRole("combobox", { name: "Audio" })) as HTMLSelectElement;
    expect(picker.value).toBe("a1");
    expect([...picker.options].map((o) => o.text)).toEqual(["English · 5.1", "French · Stereo"]);
    fireEvent.click(screen.getByRole("button", { name: "Play" }));
    fireEvent.change(picker, { target: { value: "a2" } });
    fireEvent.click(screen.getByRole("button", { name: "Play" }));
    expect(pushes).toEqual([
      { route: "player", params: { id: movie.id, positionMs: "0" } },
      { route: "player", params: { id: movie.id, positionMs: "0", audio: "a2" } },
    ]);
  });

  it("offers no choice for a file of one audio track", async () => {
    await movieOf([audio("a1", "eng", 6, true)]);
    await screen.findByRole("button", { name: "Play" });
    expect(screen.queryByRole("combobox", { name: "Audio" })).toBeNull();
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

  it("draws the page without the verdict when the server can't give one, reporting it", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
      [`POST /items/${movie.id}/playability`]: () => json({ message: "boom" }, 500),
    });
    show(model, <DetailPage params={{ id: movie.id }} />);
    await screen.findByRole("button", { name: "Play" });
    await waitFor(() =>
      expect(model.reporter.recent.map((r) => r.context)).toContain("detail.playability"),
    );
    expect(screen.queryByText(/on this device/)).toBeNull();
  });
});

describe("a page's first read", () => {
  it("shows Loading… on Home until the rows come", async () => {
    const { model } = await browsing({ [`GET /profiles/${PROFILE}/home`]: { rows: [] } });
    show(model, <HomePage params={{}} />);
    screen.getByText("Loading…");
    await screen.findByText("Nothing here yet.");
    expect(screen.queryByText("Loading…")).toBeNull();
  });

  it("shows Loading… in a library until the titles come", async () => {
    const { model } = await browsing({
      "GET /items": page([
        item("movie", { parsedTitle: "Alpha" }),
        item("movie", { parsedTitle: "Bravo" }),
      ]),
      [`GET ${STATES}`]: page([]),
    });
    show(model, <LibraryPage params={{ library: "movies" }} />);
    screen.getByText("Loading…");
    await screen.findByRole("button", { name: "Unwatched Alpha" });
    expect(screen.queryByText("Loading…")).toBeNull();
  });

  it("shows Loading… on a title's page until its details come", async () => {
    const movie = item("movie");
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
    });
    show(model, <DetailPage params={{ id: movie.id }} />);
    screen.getByText("Loading…");
    await screen.findByRole("button", { name: "Play" });
    expect(screen.queryByText("Loading…")).toBeNull();
  });

  it("shows Loading… in Search for a query until its matches come, and nothing for none", async () => {
    const { model } = await browsing({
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
    show(model, <SearchPage params={{ q: "spr" }} />);
    screen.getByText("Loading…");
    await screen.findByText("Nothing matches “spr”.");
    expect(screen.queryByText("Loading…")).toBeNull();
    cleanup();
    show(model, <SearchPage params={{}} />);
    expect(screen.queryByText("Loading…")).toBeNull();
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

  it("asks again for an episode named without its show at most once a minute, with a show among its hits", async () => {
    const tv = item("show", { parsedTitle: "Spring" });
    const { model, to } = await browsing({
      "GET /search": {
        movies: [],
        shows: [tv],
        episodes: [],
        people: [],
        artists: [],
        albums: [],
        songs: [],
        channels: [],
        videos: [],
      },
      [`GET ${PROGRESS}/${tv.id}`]: {
        showId: tv.id,
        seasons: 1,
        episodes: 2,
        unwatched: 2,
        inProgress: false,
      },
    });
    show(model, <SearchPage params={{ q: "spr" }} />);
    await screen.findByText("Spring");
    act(() => model.announce({ id: "an-episode" }));
    await new Promise((r) => setTimeout(r, SEARCH_DEBOUNCE_MS + 200));
    expect(to("/search")).toHaveLength(1);
    aMinuteOn();
    act(() => model.announce({ id: "another-episode" }));
    await waitFor(() => expect(to("/search")).toHaveLength(2));
  });

  it("keeps its answer for a change that names none of its hits", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const { model, calls } = await browsing({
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
    const asked = calls.length;
    act(() => model.announce({ id: "unrelated" }));
    await new Promise((r) => setTimeout(r, SEARCH_DEBOUNCE_MS + 200));
    expect(calls).toHaveLength(asked);
  });
});

describe("DetailPage related titles", () => {
  it("marks a collection card and a neighbor by their watch steps, none once watched", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const sibling = item("movie", { parsedTitle: "Charge" });
    const seen = item("movie", { parsedTitle: "Opener" });
    const next = item("movie", { parsedTitle: "Finale" });
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: {
        collections: [{ collection: { id: "c1", name: "Sprites" }, items: [sibling, seen] }],
        next,
      },
      [`GET ${STATES}`]: page([
        state(sibling.id, { positionMs: 1, watchStep: 40 }),
        state(seen.id, { watched: true, watchStep: 100 }),
        state(next.id, { positionMs: 1, watchStep: 65 }),
      ]),
      "GET /media-files": page([]),
    });
    show(model, <DetailPage params={{ id: movie.id }} />);
    expect(await screen.findByRole("button", { name: /^40% watched.* Charge$/ })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Opener" })).toBeTruthy();
    expect(screen.getByRole("button", { name: /^65% watched.* Finale$/ })).toBeTruthy();
  });

  it("pushes a collection card over the page and replaces it for Next", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const sibling = item("movie", { parsedTitle: "Charge" });
    const next = item("movie", { parsedTitle: "Finale" });
    const { model } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: {
        collections: [{ collection: { id: "c1", name: "Sprites" }, items: [sibling] }],
        next,
      },
      "GET /media-files": page([]),
    });
    const { pushes } = show(model, <DetailPage params={{ id: movie.id }} />);
    fireEvent.click(await screen.findByRole("button", { name: "Charge" }));
    expect(pushes).toEqual([{ route: "detail", params: { id: sibling.id } }]);
    pushes.length = 0;
    fireEvent.click(screen.getByRole("button", { name: "Finale" }));
    expect(pushes).toEqual([
      { route: "back", params: {} },
      { route: "detail", params: { id: next.id } },
    ]);
  });
});
