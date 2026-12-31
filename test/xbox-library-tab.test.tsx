import { setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import type { WebView } from "../src/shared/platform/host";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { Shell } from "../src/xbox/shell";
import { PROFILE, browsing, item, page, state, stubGrid } from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;
const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 10 };

const KEY = { enter: 13, right: 39 };

/** A controller press, past the navigation's key throttle, and the moves it settles into. */
async function press(keyCode: number) {
  await new Promise((r) => setTimeout(r, 100));
  fireEvent.keyDown(window, { keyCode });
  fireEvent.keyUp(window, { keyCode });
  await act(() => new Promise((r) => setTimeout(r, 30)));
}

const global = globalThis as { chrome?: { webview?: WebView } };
/** Whether the shell lets the system take B, as it last heard. */
let root: boolean | undefined;

beforeEach(() => {
  global.chrome = {
    webview: {
      addEventListener: () => {},
      postMessage: (m) => {
        const r = m as { type?: string; on?: boolean };
        if (r.type === "root") root = r.on;
      },
    },
  };
});

afterEach(() => {
  delete global.chrome;
});

async function shell(home: object[] = []) {
  startFocus();
  const movie = item("movie", { parsedTitle: "Sprite Fright", metadata: meta });
  const s = await browsing({
    "GET /libraries": page([{ id: "l1", kind: "movies", name: "Movies" }]),
    [`GET /profiles/${PROFILE}/home`]: { rows: home },
    "GET /items": page([movie]),
    [`GET ${STATES}`]: page([]),
    [`GET ${STATES}/${movie.id}`]: state(movie.id, { watched: true }),
  });
  render(
    <ModelProvider model={s.model}>
      <Shell />
    </ModelProvider>,
  );
  const tab = async (name: string) =>
    fireEvent.click(await screen.findByRole("tab", { name, hidden: true }));
  return { ...s, movie, tab };
}

describe("a library tab shown again", () => {
  it("keeps its titles, read once, and reads again only what changed while away", async () => {
    const { model, movie, to, tab } = await shell();
    await tab("Movies");
    const tile = await screen.findByRole("button", { name: /^Sprite Fright(,|$)/ });
    await tab("Home");
    act(() => model.announce({ id: movie.id }));
    await new Promise((r) => setTimeout(r, 50));
    expect(to(`${STATES}/${movie.id}`)).toHaveLength(0);

    await tab("Movies");
    expect(screen.getByRole("button", { name: /^Sprite Fright(,|$)/ })).toBe(tile);
    await waitFor(() => expect(to(`${STATES}/${movie.id}`)).toHaveLength(1));
    expect(to("/items")).toHaveLength(1);
    expect(to(STATES)).toHaveLength(1);
  });

  it("reads its titles again whole once shown after a change to anything", async () => {
    const { model, to, tab } = await shell();
    await tab("Movies");
    await screen.findByRole("button", { name: /^Sprite Fright(,|$)/ });
    await tab("Home");
    act(() => model.announce());
    await new Promise((r) => setTimeout(r, 50));
    expect(to("/items")).toHaveLength(1);

    await tab("Movies");
    await waitFor(() => expect(to("/items")).toHaveLength(2));
    expect(to(STATES)).toHaveLength(2);
  });

  it("takes no command while hidden, so B on Home stays the system's", async () => {
    const { tab } = await shell();
    await tab("Movies");
    await screen.findByRole("button", { name: /^Sprite Fright(,|$)/ });
    fireEvent.click(screen.getByRole("button", { name: /^Sort:/ }));
    await screen.findByRole("button", { name: "Reverse order" });
    await waitFor(() => expect(root).toBe(false));
    await tab("Home");
    await waitFor(() => expect(root).toBe(true));
  });

  it("reaches each kept tab's own Sort, with TV and Movies both kept", async () => {
    startFocus();
    const movie = item("movie", { parsedTitle: "Sprite Fright", metadata: meta });
    const show = item("show", { parsedTitle: "Agent 327", metadata: meta });
    const { model } = await browsing({
      "GET /libraries": page([
        { id: "l1", kind: "movies", name: "Movies" },
        { id: "l2", kind: "tv", name: "TV" },
      ]),
      [`GET /profiles/${PROFILE}/home`]: { rows: [] },
      "GET /items": (c) => page([c.query.get("kind") === "show" ? show : movie]),
      [`GET ${STATES}`]: page([]),
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    const tab = async (name: string) =>
      fireEvent.click(await screen.findByRole("tab", { name, hidden: true }));
    await tab("Movies");
    await screen.findByRole("button", { name: /^Sprite Fright(,|$)/ });
    await tab("TV");
    await screen.findByRole("button", { name: /^Agent 327(,|$)/ });
    for (const [name, group] of [
      ["Movies", "library-movie"],
      ["TV", "library-show"],
    ]) {
      await tab(name);
      // Onto the tab's Unwatched, its first control.
      await act(() => setFocus(group));
      const at = document.activeElement!;
      const bar = at.closest<HTMLElement>(".library-bar")!;
      expect(at).toBe(within(bar).getByRole("button", { name: /^Unwatched/ }));
      await press(KEY.right);
      const sort = within(bar).getByRole("button", { name: /^Sort:/ });
      expect(document.activeElement).toBe(sort);
      await press(KEY.enter);
      await screen.findByRole("button", { name: "Reverse order", hidden: true });
      // A on the sort already chosen, focused as the menu opens, closes it.
      await press(KEY.enter);
      expect(screen.queryByRole("button", { name: "Reverse order", hidden: true })).toBeNull();
      expect(document.activeElement).toBe(sort);
    }
  });

  it("follows the server's libraries after a change to anything", async () => {
    startFocus();
    let kinds = ["movies"];
    const { model } = await browsing({
      "GET /libraries": () => page(kinds.map((kind) => ({ id: kind, kind, name: kind }))),
      [`GET /profiles/${PROFILE}/home`]: { rows: [] },
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    await screen.findByRole("tab", { name: "Movies", hidden: true });
    kinds = ["tv"];
    act(() => model.announce());
    await screen.findByRole("tab", { name: "TV", hidden: true });
    expect(screen.queryByRole("tab", { name: "Movies", hidden: true })).toBeNull();
  });

  it("follows a library added on the server as its scan is heard", async () => {
    startFocus();
    let kinds = ["movies"];
    let scanned = () => {};
    const { model } = await browsing({
      "GET /libraries": () => page(kinds.map((kind) => ({ id: kind, kind, name: kind }))),
      [`GET /profiles/${PROFILE}/home`]: { rows: [] },
      "GET /events": (c) =>
        !c.query.has("after")
          ? { cursor: "0", resync: false, events: [] }
          : c.query.get("after") === "0"
            ? new Promise<void>((r) => (scanned = r)).then(() => ({
                cursor: "1",
                resync: false,
                events: [{ kind: "library", libraryId: "tv" }],
              }))
            : new Promise(() => {}),
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    await screen.findByRole("tab", { name: "Movies", hidden: true });
    kinds = ["movies", "tv"];
    scanned();
    await screen.findByRole("tab", { name: "TV", hidden: true });
  });

  it("gives focus entering the tabs' screen to the tab shown, not one kept hidden", async () => {
    const other = item("movie", { parsedTitle: "Charge", metadata: meta });
    const { tab } = await shell([{ kind: "recently_added", entries: [{ item: other }] }]);
    await tab("Movies");
    const tile = await screen.findByRole("button", { name: /^Sprite Fright(,|$)/ });
    await act(() => setFocus("library-movie"));
    expect(tile.closest(".tab-content")?.contains(document.activeElement)).toBe(true);
    await tab("Home");
    // As Down from the tab bar enters it.
    await act(() => setFocus("shell-tab-content"));
    expect(document.activeElement).toBe(screen.getByRole("button", { name: /^Charge(,|$)/ }));
  });
});

describe("a library tab kept hidden", () => {
  it("holds only the tiles it drew, and shows again scrolled and focused where it was", async () => {
    startFocus();
    const all = Array.from({ length: 100 }, (_, i) =>
      item("movie", {
        parsedTitle: `M${String(i).padStart(3, "0")}`,
        addedAt: new Date(Date.UTC(2026, 0, 1) - i * 60_000).toISOString(),
        metadata: meta,
      }),
    );
    const { model } = await browsing({
      "GET /libraries": page([{ id: "l1", kind: "movies", name: "Movies" }]),
      [`GET /profiles/${PROFILE}/home`]: { rows: [] },
      "GET /items": page(all),
      [`GET ${STATES}`]: page([]),
    });
    // The page's scroll, which a browser loses as the tab is hidden.
    let scrolled = 0;
    const undo = stubGrid(() => scrolled);
    try {
      render(
        <ModelProvider model={model}>
          <Shell />
        </ModelProvider>,
      );
      const tab = async (name: string) =>
        fireEvent.click(await screen.findByRole("tab", { name, hidden: true }));
      await tab("Movies");
      await screen.findByRole("button", { name: /^M000(,|$)/ });
      const movies = document.querySelector<HTMLElement>(".tab-content .page.browse")!;
      Object.defineProperty(movies, "scrollTop", {
        configurable: true,
        get: () => scrolled,
        set: (v: number) => (scrolled = v),
      });
      const tiles = () => movies.querySelectorAll(".tile").length;
      scrolled = 12 * 240;
      await act(() => void fireEvent.scroll(movies));
      // Rows 9 to 16 of 17.
      expect(tiles()).toBe(46);
      await act(() => setFocus(`library-movie-${all[60].id}`));
      await waitFor(() =>
        expect(document.activeElement?.getAttribute("aria-label")).toMatch(/^M060(,|$)/),
      );

      await tab("Home");
      scrolled = 0;
      expect(tiles()).toBe(46);
      await tab("Movies");
      expect(scrolled).toBe(12 * 240);
      expect(tiles()).toBe(46);
      // As Down from the tab bar enters it.
      await act(() => setFocus("shell-tab-content"));
      expect(document.activeElement).toBe(screen.getByRole("button", { name: /^M060(,|$)/ }));
    } finally {
      undo();
    }
  });
});
