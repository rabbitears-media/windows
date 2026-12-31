import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { dispatch } from "../src/xbox/nav";
import { Shell } from "../src/xbox/shell";
import { PROFILE, browsing, item, notFound, page, state, type Answer } from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;
const SESSION = "0190a000-0000-7000-8000-000000000e07";
const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 10 };

const stream = {
  sessionId: SESSION,
  mediaFileId: "0190a000-0000-7000-8000-000000000e09",
  entry: {
    position: 0,
    verdict: "direct_play",
    videoAction: "copy",
    audioAction: "copy",
    subtitleAction: "none",
    bad: false,
  },
  streamUrl: "/api/v2/streams/k/0/file",
  streamKind: "file",
  positionMs: 60_000,
  negotiated: { verdict: "direct_play", width: 1920, height: 1080, bitrate: 8e6 },
  rungs: [],
  sidecars: [],
};

async function shell(routes: Record<string, Answer>) {
  startFocus();
  const s = await browsing({
    "GET /libraries": page([{ id: "l1", kind: "movies", name: "Movies" }]),
    "GET /media-files": page([]),
    "POST /playback/sessions": () => new Response(JSON.stringify(stream), { status: 201 }),
    [`DELETE /playback/sessions/${SESSION}`]: null,
    [`PUT /playback/sessions/${SESSION}/position`]: null,
    ...routes,
  });
  render(
    <ModelProvider model={s.model}>
      <Shell />
    </ModelProvider>,
  );
  const requests = () => s.calls.map((c) => `${c.method} ${c.path}`);
  return { ...s, requests };
}

afterEach(cleanup);

describe("returning from the player", () => {
  it("shows the detail page kept, read again for what played, then the library reading only that title", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright", metadata: meta });
    const other = item("movie", { parsedTitle: "Charge", metadata: meta });
    let w = state(movie.id, { positionMs: 60_000 });
    const { requests } = await shell({
      [`GET /profiles/${PROFILE}/home`]: { rows: [] },
      "GET /items": page([movie, other]),
      [`GET ${STATES}`]: page([]),
      [`GET ${STATES}/${movie.id}`]: () => w,
      [`GET /items/${movie.id}`]: movie,
      [`GET /items/${movie.id}/related`]: { collections: [] },
    });
    fireEvent.click(await screen.findByRole("tab", { name: "Movies", hidden: true }));
    await screen.findByText("2 movies");
    fireEvent.click(screen.getByRole("button", { name: "Sprite Fright" }));
    const resume = await screen.findByRole("button", { name: "Resume" });
    fireEvent.click(resume);
    await waitFor(() => expect(requests()).toContain("POST /playback/sessions"));
    await waitFor(() => expect(document.querySelector("video")?.getAttribute("src")).toBeTruthy());
    const before = requests().length;
    w = state(movie.id, { watched: true });

    act(() => void dispatch("back"));
    await screen.findByRole("button", { name: "Play" });
    // The same page, drawn again with what played, not a new one.
    expect(screen.getByRole("button", { name: "Play" })).toBe(resume);
    const afterPlayer = requests().slice(before);
    expect(afterPlayer).toContain(`DELETE /playback/sessions/${SESSION}`);
    expect(afterPlayer.filter((r) => r === `GET /items/${movie.id}`)).toHaveLength(1);
    expect(afterPlayer).not.toContain("GET /items");

    const shown = requests().length;
    act(() => void dispatch("back"));
    await waitFor(() => expect(requests().slice(shown)).toEqual([`GET ${STATES}/${movie.id}`]));
    await new Promise((r) => setTimeout(r, 50));
    expect(requests().slice(shown)).toEqual([`GET ${STATES}/${movie.id}`]);
  });
});

describe("Home", () => {
  it("reads its rows again only once shown after a change, not on a mere return", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright", metadata: meta });
    const { requests, to } = await shell({
      [`GET /profiles/${PROFILE}/home`]: {
        rows: [{ kind: "recently_added", entries: [{ item: movie }] }],
      },
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}`]: movie,
      [`GET /items/${movie.id}/related`]: { collections: [] },
      [`PUT ${STATES}/batch`]: null,
    });
    const home = `/profiles/${PROFILE}/home`;
    fireEvent.click(await screen.findByRole("button", { name: "Sprite Fright" }));
    await screen.findByRole("button", { name: "Play" });
    act(() => void dispatch("back"));
    await screen.findByText("Recently added");
    await new Promise((r) => setTimeout(r, 50));
    expect(to(home)).toHaveLength(1);

    fireEvent.click(screen.getByRole("button", { name: "Sprite Fright" }));
    fireEvent.click(await screen.findByRole("button", { name: "Mark as watched" }));
    await waitFor(() => expect(requests()).toContain(`PUT ${STATES}/batch`));
    await new Promise((r) => setTimeout(r, 50));
    expect(to(home)).toHaveLength(1);
    act(() => void dispatch("back"));
    await waitFor(() => expect(to(home)).toHaveLength(2));
    await new Promise((r) => setTimeout(r, 50));
    expect(to(home)).toHaveLength(2);
  });
});

describe("the Play key", () => {
  it("is not taken by a page kept under one still loading", async () => {
    const season = item("season", { parsedTitle: "Autumn", seasonNumber: 1, metadata: meta });
    const episode = item("episode", {
      parentId: season.id,
      seasonNumber: 1,
      episodeNumber: 1,
      metadata: { ...meta, title: "Pilot" },
    });
    const { requests } = await shell({
      [`GET /profiles/${PROFILE}/home`]: {
        rows: [{ kind: "recently_added", entries: [{ item: season }] }],
      },
      [`GET /items/${season.id}`]: season,
      "GET /items": page([episode]),
      [`GET ${STATES}`]: page([]),
      // The episode's page never loads.
      [`GET /items/${episode.id}`]: () => new Promise(() => {}),
    });
    fireEvent.click(await screen.findByRole("button", { name: "Autumn" }));
    fireEvent.click(await screen.findByRole("button", { name: "1. Pilot" }));
    let taken = true;
    act(() => void (taken = dispatch("play")));
    expect(taken).toBe(false);
    await new Promise((r) => setTimeout(r, 50));
    expect(requests()).not.toContain("POST /playback/sessions");
  });
});
