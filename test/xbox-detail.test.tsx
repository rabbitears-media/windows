// A movie's Xbox details page: its Edition and Audio picks beside Play, as tvOS's.
import { SpatialNavigation, setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { act, fireEvent, screen, waitFor } from "@testing-library/react";
import { useState } from "react";
import { describe, expect, it } from "vitest";
import { DetailScreen } from "../src/xbox/screens/detail";
import { PROFILE, browsing, item, notFound, page, renderScreen, state } from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;

const cut = (name: string, isDefault: boolean, id: string) => ({
  id,
  name,
  isDefault,
  runtimeMs: 7_200_000,
  copies: [{ mediaFileId: `f-${id}`, quality: "1080p" }],
});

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

async function movieOf(
  editions: ReturnType<typeof cut>[],
  saved?: { positionMs: number; editionId: string },
  files: { id: string; tracks: ReturnType<typeof audio>[] }[] = [],
) {
  const movie = item("movie", { parsedTitle: "Sprite Fright", editions });
  const { model } = await browsing({
    [`GET /items/${movie.id}`]: movie,
    [`GET ${STATES}/${movie.id}`]: saved ? state(movie.id, saved) : () => notFound(),
    [`GET /items/${movie.id}/related`]: { collections: [] },
    "GET /media-files": page(
      files.map((f) => ({ ...f, path: `/m/${f.id}.mkv`, sizeBytes: 1e9, chapters: [] })),
    ),
  });
  return { movie, ...renderScreen(model, <DetailScreen params={{ id: movie.id }} />) };
}

const press = (name: string | RegExp) => fireEvent.click(screen.getByRole("button", { name }));

describe("DetailScreen edition choice", () => {
  it("plays the edition picked, offering Resume only for the one the position was saved in", async () => {
    const { movie, pushes } = await movieOf(
      [cut("Theatrical", true, "e1"), cut("Extended", false, "e2")],
      { positionMs: 60_000, editionId: "e2" },
    );
    const edition = await screen.findByRole("button", { name: /^Edition: / });
    expect(edition.textContent?.trim()).toBe("Extended");
    expect(screen.getByRole("button", { name: "Resume" })).toBeTruthy();
    press(/^Edition: /);
    expect(screen.getAllByRole("button", { name: /·/ }).map((b) => b.textContent?.trim())).toEqual([
      "Theatrical · 2h · 1080p",
      "Extended · 2h · 1080p",
    ]);
    press("Theatrical · 2h · 1080p");
    expect(screen.queryByRole("button", { name: /·/ })).toBeNull();
    expect(edition.textContent?.trim()).toBe("Theatrical");
    expect(screen.queryByRole("button", { name: "Resume" })).toBeNull();
    press("Play");
    expect(pushes).toEqual([
      { route: "player", params: { id: movie.id, positionMs: "0", edition: "e1" } },
    ]);
  });

  it("gives focus back to its own Edition once a page stacked over it is gone", async () => {
    const editions = [cut("Theatrical", true, "e1"), cut("Extended", false, "e2")];
    const under = item("movie", { parsedTitle: "Sprite Fright", editions });
    const over = item("movie", { parsedTitle: "Charge", editions });
    const routes = Object.fromEntries(
      [under, over].flatMap((m) => [
        [`GET /items/${m.id}`, m],
        [`GET ${STATES}/${m.id}`, () => notFound()],
        [`GET /items/${m.id}/related`, { collections: [] }],
      ]),
    );
    const { model } = await browsing({ ...routes, "GET /media-files": page([]) });
    let pop = () => {};
    function Stacked() {
      const [top, setTop] = useState(true);
      pop = () => setTop(false);
      return (
        <>
          <DetailScreen params={{ id: under.id }} />
          {top ? <DetailScreen params={{ id: over.id }} /> : null}
        </>
      );
    }
    renderScreen(model, <Stacked />);
    await waitFor(() =>
      expect(screen.getAllByRole("button", { name: /^Edition: / })).toHaveLength(2),
    );
    act(() => pop());
    const edition = screen.getByRole("button", { name: /^Edition: / });
    press(/^Edition: /);
    press("Extended · 2h · 1080p");
    await waitFor(() => expect(document.activeElement).toBe(edition));
  });

  it("names the choice shown and marks the chosen row as pressed, for Narrator", async () => {
    await movieOf([cut("Theatrical", true, "e1"), cut("Extended", false, "e2")], {
      positionMs: 60_000,
      editionId: "e2",
    });
    await screen.findByRole("button", { name: "Edition: Extended" });
    press(/^Edition: /);
    expect(screen.getByRole("button", { name: /^Extended · /, pressed: true })).toBeTruthy();
    expect(screen.getByRole("button", { name: /^Theatrical · /, pressed: false })).toBeTruthy();
  });

  it("offers no choice for a title of one edition", async () => {
    await movieOf([cut("Theatrical", true, "e1")]);
    await screen.findByRole("button", { name: "Play" });
    expect(screen.queryByRole("button", { name: /^Edition: / })).toBeNull();
  });
});

describe("DetailScreen", () => {
  it("reads its title again after a change to anything", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const { model, to } = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
    });
    renderScreen(model, <DetailScreen params={{ id: movie.id }} />);
    await screen.findByRole("button", { name: "Play" });
    expect(to(`/items/${movie.id}`)).toHaveLength(1);
    act(() => model.announce());
    await waitFor(() => expect(to(`/items/${movie.id}`)).toHaveLength(2));
  });
});

describe("DetailScreen audio choice", () => {
  it("plays the audio track picked from the chosen edition's file, its default shown until one is", async () => {
    const { movie, pushes } = await movieOf(
      [cut("Theatrical", true, "e1"), cut("Extended", false, "e2")],
      undefined,
      [
        { id: "f-e1", tracks: [audio("a1", "eng", 6, true), audio("a2", "fra", 2, false)] },
        { id: "f-e2", tracks: [audio("b1", "eng", 2, true), audio("b2", "deu", 6, false)] },
      ],
    );
    const pick = await screen.findByRole("button", { name: /^Audio: / });
    expect(pick.textContent?.trim()).toBe("English · 5.1");
    press(/^Audio: /);
    press("French · Stereo");
    expect(pick.textContent?.trim()).toBe("French · Stereo");
    press("Play");
    press(/^Edition: /);
    press("Extended · 2h · 1080p");
    expect(pick.textContent?.trim()).toBe("English · Stereo");
    press("Play");
    expect(pushes).toEqual([
      { route: "player", params: { id: movie.id, positionMs: "0", edition: "e1", audio: "a2" } },
      { route: "player", params: { id: movie.id, positionMs: "0", edition: "e2" } },
    ]);
  });

  it("names the audio shown", async () => {
    await movieOf([cut("Theatrical", true, "e1")], undefined, [
      { id: "f-e1", tracks: [audio("a1", "eng", 6, true), audio("a2", "fra", 2, false)] },
    ]);
    expect(await screen.findByRole("button", { name: "Audio: English · 5.1" })).toBeTruthy();
  });

  it("offers no choice for a file of one audio track", async () => {
    await movieOf([cut("Theatrical", true, "e1")], undefined, [
      { id: "f-e1", tracks: [audio("a1", "eng", 6, true)] },
    ]);
    await screen.findByRole("button", { name: "Play" });
    expect(screen.queryByRole("button", { name: /^Audio: / })).toBeNull();
  });
});

describe("DetailScreen season", () => {
  it("keeps focus on Mark as watched when marking moves the episode Play picks", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 10 };
    const season = item("season", { parsedTitle: "Autumn", seasonNumber: 1, metadata: meta });
    const episodes = [1, 2, 3].map((n) =>
      item("episode", {
        parentId: season.id,
        seasonNumber: 1,
        episodeNumber: n,
        metadata: { ...meta, title: `Ep ${n}` },
      }),
    );
    let all = false;
    const { model } = await browsing({
      [`GET /items/${season.id}`]: season,
      "GET /items": page(episodes),
      [`GET ${STATES}`]: () =>
        page(
          episodes
            .slice(0, all ? 3 : 1)
            .map((e, i) =>
              state(e.id, { watched: true, lastPlayedAt: `2026-01-0${i + 1}T00:00:00Z` }),
            ),
        ),
      [`PUT ${STATES}/batch`]: () => {
        all = true;
        return null;
      },
    });
    renderScreen(model, <DetailScreen params={{ id: season.id }} />);
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole("button", { name: /^2\. Ep 2/ })),
    );
    const mark = screen.getByRole("button", { name: "Mark as watched" });
    // The button has no key of its own; the navigation's registry knows the one it was given.
    const registry = SpatialNavigation as unknown as {
      focusableComponents: Record<string, { node: Element }>;
    };
    const key = Object.entries(registry.focusableComponents).find(([, c]) => c.node === mark)![0];
    await act(() => setFocus(key));
    expect(document.activeElement).toBe(mark);
    await new Promise((r) => setTimeout(r, 100));
    fireEvent.keyDown(window, { keyCode: 13 });
    fireEvent.keyUp(window, { keyCode: 13 });
    await screen.findByRole("button", { name: "Mark as unwatched" });
    await waitFor(() =>
      expect(screen.getByRole("button", { name: /^1\. Ep 1/ }).className).toContain("current"),
    );
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "Mark as unwatched" }));
  });
});

describe("DetailScreen episode rows", () => {
  it("name the episode with its line, watch state and overview", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 10 };
    const season = item("season", { parsedTitle: "Autumn", seasonNumber: 1, metadata: meta });
    const episode = item("episode", {
      parentId: season.id,
      seasonNumber: 1,
      episodeNumber: 1,
      metadata: { ...meta, title: "Ep 1", overview: "A quiet start." },
    });
    const { model } = await browsing({
      [`GET /items/${season.id}`]: season,
      "GET /items": page([episode]),
      [`GET ${STATES}`]: () => page([state(episode.id, { positionMs: 300_000 })]),
    });
    renderScreen(model, <DetailScreen params={{ id: season.id }} />);
    const row = await screen.findByRole("button", { name: /^1\. Ep 1/ });
    const line = row.querySelector(".episode-line")?.textContent;
    expect(line).toBeTruthy();
    expect(row).toBe(
      screen.getByRole("button", { name: `1. Ep 1, ${line}, 50% watched, A quiet start.` }),
    );
  });
});

describe("DetailScreen related titles", () => {
  it("marks a collection tile and a neighbor by their watch steps, none once watched", async () => {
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
    renderScreen(model, <DetailScreen params={{ id: movie.id }} />);
    await screen.findByRole("button", { name: "Play" });
    expect(screen.getByRole("button", { name: "Charge, 40% watched" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Opener" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Finale, 65% watched" })).toBeTruthy();
  });

  it("pushes a collection tile over the page and replaces it for Next", async () => {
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
    const { pushes } = renderScreen(model, <DetailScreen params={{ id: movie.id }} />);
    await screen.findByRole("button", { name: "Play" });
    press("Charge");
    expect(pushes).toEqual([{ route: "detail", params: { id: sibling.id } }]);
    pushes.length = 0;
    press("Finale");
    expect(pushes).toEqual([
      { route: "pop", params: {} },
      { route: "detail", params: { id: next.id } },
    ]);
  });
});
