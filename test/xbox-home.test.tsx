import { getCurrentFocusKey, setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { dispatch } from "../src/xbox/nav";
import { HomeScreen } from "../src/xbox/screens/home";
import { Shell } from "../src/xbox/shell";
import { PROFILE, browsing, item, json, page, renderScreen, state, type Answer } from "./support";

const HOME = `GET /profiles/${PROFILE}/home`;
const RIGHT = 39;
const ENTER = 13;

/** A controller press, past the navigation's key throttle, and the moves it settles into. */
async function press(keyCode: number) {
  await new Promise((r) => setTimeout(r, 100));
  fireEvent.keyDown(window, { keyCode });
  fireEvent.keyUp(window, { keyCode });
  await act(() => new Promise((r) => setTimeout(r, 30)));
}

afterEach(() => {
  // As at launch, focus rests on no control.
  setFocus("nowhere");
});

describe("Home with no tile", () => {
  it.each<[string, Answer, string]>([
    ["has no rows", { rows: [] }, "Nothing here yet."],
    ["fails to load", json({ message: "boom" }, 500), "Home isn’t available right now."],
  ])("focuses the tab bar when it %s, so the D-pad reaches the tabs", async (_, home, text) => {
    startFocus();
    const { model } = await browsing({
      "GET /libraries": page([{ id: "l1", kind: "movies", name: "Movies" }]),
      [HOME]: () => home,
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    await screen.findByText(text);
    await waitFor(() => expect(getCurrentFocusKey()).toBe("tab-home"));
    await press(RIGHT);
    expect(getCurrentFocusKey()).toMatch(/^tab-(movies|search)$/);
  });
});

describe("the Play key on the hero", () => {
  it("plays the title the hero shows after Home reads its rows again", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 10 };
    const alpha = item("movie", { parsedTitle: "Alpha", metadata: meta });
    const bravo = item("movie", { parsedTitle: "Bravo", metadata: meta });
    const entry = (i: typeof alpha) => ({
      item: i,
      watchState: state(i.id, { positionMs: 60_000 }),
    });
    let entries = [entry(alpha), entry(bravo)];
    const { model } = await browsing({
      [HOME]: () => ({ rows: [{ kind: "continue_watching", entries }] }),
    });
    const { pushes } = renderScreen(model, <HomeScreen params={{}} />);
    const resume = await screen.findByRole("button", { name: "Resume" });
    await waitFor(() => expect(document.activeElement).toBe(resume));

    entries = [entry(bravo)];
    act(() => model.announce({ id: alpha.id }));
    await waitFor(() => expect(document.querySelector(".hero-title")?.textContent).toBe("Bravo"));
    expect(document.activeElement).toBe(resume);
    act(() => void dispatch("play"));
    expect(pushes).toEqual([{ route: "player", params: { id: bravo.id } }]);
  });
});

describe("Home rows", () => {
  it("keeps focus on a tile when a reread adds a row above it", async () => {
    const recent = ["Alpha", "Bravo", "Charlie"].map((t) => item("movie", { parsedTitle: t }));
    const resume = item("movie", { parsedTitle: "Delta" });
    let rows: object[] = [{ kind: "recently_added", entries: recent.map((i) => ({ item: i })) }];
    const { model } = await browsing({ [HOME]: () => ({ rows }) });
    renderScreen(model, <HomeScreen params={{}} />);
    await screen.findByRole("button", { name: /^Alpha/ });
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole("button", { name: /^Alpha/ })),
    );
    await press(RIGHT);
    const bravo = screen.getByRole("button", { name: /^Bravo/ });
    expect(document.activeElement).toBe(bravo);

    rows = [
      {
        kind: "continue_watching",
        entries: [{ item: resume, watchState: state(resume.id, { positionMs: 60_000 }) }],
      },
      ...rows,
    ];
    act(() => model.announce({ id: resume.id }));
    await screen.findByRole("button", { name: "Resume" });
    expect(screen.getByRole("button", { name: /^Bravo/ })).toBe(bravo);
    expect(document.activeElement).toBe(bravo);
  });
});

describe("A on the Search tab", () => {
  it("focuses the search field, drawn first if the tab was only focused", async () => {
    startFocus();
    const { model } = await browsing({
      "GET /libraries": page([]),
      [HOME]: () => ({ rows: [] }),
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    await screen.findByText("Nothing here yet.");
    await act(() => setFocus("tab-search"));
    await press(ENTER);
    await waitFor(() => expect(getCurrentFocusKey()).toBe("search-field"));
    expect(document.activeElement).toBe(screen.getByRole("group", { name: "Search" }));
  });
});

describe("a tile's accessible name", () => {
  it("carries the title, the line under it and the watch state", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 90 };
    const half = item("movie", { parsedTitle: "Alpha", metadata: meta });
    const { model } = await browsing({
      [HOME]: () => ({
        rows: [
          {
            kind: "recently_added",
            entries: [{ item: half, watchState: state(half.id, { positionMs: 2_700_000 }) }],
          },
        ],
      }),
    });
    renderScreen(model, <HomeScreen params={{}} />);
    const tile = await screen.findByRole("button", { name: /^Alpha/ });
    const line = tile.querySelector(".tile-line")?.textContent;
    expect(line).toBeTruthy();
    expect(tile).toBe(screen.getByRole("button", { name: `Alpha, ${line}, 50% watched` }));
  });
});
