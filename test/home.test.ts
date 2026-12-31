import type { Schemas } from "@rabbit-ears/core";
import { setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { act, cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { createElement, useState } from "react";
import { describe, expect, it } from "vitest";
import {
  entryStep,
  entrySub,
  entryTitle,
  loadHome,
  progressing,
  rowName,
  tileTitle,
} from "../src/shared/app/home";
import { detailStep } from "../src/shared/app/detail";
import { loadTitles } from "../src/shared/app/library";
import { search } from "../src/shared/app/search";
import { ShownContext } from "../src/shared/ui/shown";
import { dispatch } from "../src/xbox/nav";
import { HomeScreen } from "../src/xbox/screens/home";
import { PROFILE, browsing, fakeServer, item, page, renderScreen, state } from "./support";

const noMatches = {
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

const video = { id: "v1", title: "A video" } as Schemas["YouTubeVideo"];
const station = { id: "st1", name: "A station" } as Schemas["Station"];

describe("loadHome", () => {
  it("asks for the profile's rows of today and keeps only titles", async () => {
    const movie = item("movie");
    const show = item("show");
    const s = fakeServer({
      [`GET /profiles/${PROFILE}/home`]: {
        rows: [
          { kind: "continue_watching", entries: [{ video }, { item: movie }] },
          { kind: "on_now", entries: [{ station }] },
          { kind: "new_videos", entries: [{ video }] },
          { kind: "next_up", entries: [{ video }] },
          { kind: "recently_added", entries: [{ item: show }] },
        ],
      },
    });
    const rows = await loadHome(s.ctx, () => "2026-12-24");
    expect(s.calls[0].query.get("date")).toBe("2026-12-24");
    expect(rows.map((r) => r.kind)).toEqual(["continue_watching", "recently_added"]);
    expect(rows[0].entries).toEqual([{ item: movie }]);
  });

  it("leaves out an item of a kind a newer server adds, and a row left empty by it", async () => {
    const movie = item("movie");
    const future = { ...item("movie"), kind: "future-value" } as unknown as Schemas["Item"];
    const s = fakeServer({
      [`GET /profiles/${PROFILE}/home`]: {
        rows: [
          { kind: "continue_watching", entries: [{ item: future }, { item: movie }] },
          { kind: "next_up", entries: [{ item: future }] },
        ],
      },
    });
    const rows = await loadHome(s.ctx, () => "2026-12-24");
    expect(rows.map((r) => r.kind)).toEqual(["continue_watching"]);
    expect(rows[0].entries).toEqual([{ item: movie }]);
  });
});

describe("rowName", () => {
  it("names an occasion's row by its headline, else its name, and the rest by kind", () => {
    const occasion: Schemas["ActiveOccasion"] = {
      id: "o",
      name: "Halloween",
      headline: "Spooky season",
      wash: { strength: 0, brightness: 0, sharpness: 0, reach: 0 },
      anchorDate: "2026-10-31",
      firstDate: "2026-10-01",
      lastDate: "2026-10-31",
    };
    expect(rowName({ kind: "occasion", occasion, entries: [] })).toBe("Spooky season");
    expect(
      rowName({ kind: "occasion", occasion: { ...occasion, headline: "" }, entries: [] }),
    ).toBe("Halloween");
    expect(rowName({ kind: "next_up", entries: [] })).toBe("Next up");
    expect(rowName({ kind: "recently_added", entries: [] })).toBe("Recently added");
  });
});

describe("entries", () => {
  const ep = item("episode", {
    seasonNumber: 1,
    episodeNumber: 5,
    showTitle: "The Show",
    metadata: { provider: "tmdb", status: "matched", title: "The Pilot", runtimeMinutes: 30 },
    // An episode's posterUrl is its still.
    posterUrl: "/art/still",
  });

  it("names an episode by its show and says what is left of it", () => {
    const e = { item: ep, watchState: state(ep.id, { positionMs: 12 * 60000, watchStep: 40 }) };
    const hero = progressing(e, true)!;
    expect(entryTitle(e)).toBe("The Show");
    expect(hero.line).toBe("S1 E5 · The Pilot · 18m left");
    expect(progressing(e, false)!.line).toBe("S1 E5 · 18m left");
    expect(hero.fraction).toBeCloseTo(0.4);
    expect(hero.step).toBe(40);
    expect(hero.art).toBe("/art/still");
    // The hero draws the show's backdrop, the show as the entry gives it; without one, the still.
    const show = item("show", { backdropUrl: "/art/backdrop", posterUrl: "/art/poster" });
    expect(progressing({ ...e, show }, true)!.hero).toBe("/art/backdrop");
    expect(progressing({ ...e, show }, true)!.art).toBe("/art/still");
    expect(hero.hero).toBe("/art/still");
    // Resume: no position, so the player takes the server's.
    expect(hero.play).toEqual({ id: ep.id });
  });

  it("draws a movie's year from the release date when its filename has none", () => {
    const meta = {
      provider: "tmdb" as const,
      status: "matched" as const,
      runtimeMinutes: 114,
      releaseDate: "2026-03-01",
    };
    expect(entrySub({ item: item("movie", { metadata: meta }) })).toBe("1h 54m · 2026");
    expect(entrySub({ item: item("movie", { parsedYear: 1999, metadata: meta }) })).toBe(
      "1h 54m · 1999",
    );
  });

  it("names an episode on a tile by its own title, a season by its show", () => {
    expect(tileTitle({ item: ep })).toBe("The Pilot");
    expect(entrySub({ item: ep })).toBe("30m · The Show");
    const season = item("season", { showTitle: "The Show", seasonNumber: 2 });
    expect(tileTitle({ item: season })).toBe("The Show");
    const movie = item("movie", { parsedTitle: "Charge" });
    expect(tileTitle({ item: movie })).toBe("Charge");
  });

  it("steps a show by its progress, and leaves one the progress omits unmarked", () => {
    const show = item("show");
    const progress = { showId: show.id, seasons: 2, episodes: 10, unwatched: 5, inProgress: false };
    expect(entryStep({ item: show, showProgress: progress })).toBe(50);
    expect(entryStep({ item: show, showProgress: { ...progress, watchStep: 55 } })).toBe(55);
    expect(entryStep({ item: show })).toBe(100);
  });

  it("steps a movie by its watch state, unwatched with none", () => {
    const movie = item("movie");
    expect(entryStep({ item: movie })).toBe(0);
    expect(entryStep({ item: movie, watchState: state(movie.id, { watched: true }) })).toBe(100);
  });

  it("steps a started movie without the server's step as Library and Search do", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 100 };
    const movie = item("movie", { metadata: meta });
    const w = state(movie.id, { positionMs: 25 * 60000 });
    const s = fakeServer({
      "GET /items": page([movie]),
      [`GET /profiles/${PROFILE}/watch-state`]: page([w]),
      [`GET /profiles/${PROFILE}/watch-state/${movie.id}`]: w,
      "GET /search": { ...noMatches, movies: [movie] },
    });
    const [listed] = await loadTitles(s.ctx, "movie", () => {});
    const hits = await search(s.ctx, "q", () => {});
    expect(listed.step).toBe(25);
    expect(hits.movies![0].step).toBe(25);
    const e = { item: movie, watchState: w };
    expect(entryStep(e)).toBe(25);
    expect(progressing(e, true)!.step).toBe(25);
    const d = {
      item: movie,
      seasons: [],
      episodes: [],
      files: [],
      states: new Map([[movie.id, w]]),
    };
    expect(detailStep(d)).toBe(25);
  });

  it("says where a playlist's current title has got to in place of its own line", () => {
    const movie = item("movie", { parsedYear: 1999 });
    const playlist = { id: "p", name: "Mix" } as Schemas["Playlist"];
    const playlistProgress = { index: 3, count: 27 } as Schemas["PlaylistProgress"];
    expect(entrySub({ item: movie, playlist, playlistProgress })).toBe("4 of 27 in Mix");
    expect(entrySub({ item: movie })).toBe("1999");
  });
});

describe("an entry's play", () => {
  const movie = item("movie");
  const resuming = state(movie.id, { positionMs: 60000, editionId: "e2" });

  it("plays a playlist's current title at its row of the playlist", () => {
    const playlist = { id: "p", name: "Mix" } as Schemas["Playlist"];
    const playlistProgress = { index: 3, count: 27 } as Schemas["PlaylistProgress"];
    expect(progressing({ item: movie, playlist, playlistProgress }, false)!.play).toEqual({
      id: movie.id,
      playlistId: "p",
      index: 3,
    });
  });

  it("plays a collection's current movie in the collection, in the edition it resumes", () => {
    const collection = { id: "c", name: "Saga" } as Schemas["Collection"];
    const collectionProgress = { index: 1, count: 3 } as Schemas["CollectionProgress"];
    const e = { item: movie, collection, collectionProgress, watchState: resuming };
    expect(progressing(e, false)!.play).toEqual({
      id: movie.id,
      collectionId: "c",
      editionId: "e2",
    });
  });

  it("resumes a title in the edition it was playing", () => {
    expect(progressing({ item: movie, watchState: resuming }, false)!.play).toEqual({
      id: movie.id,
      editionId: "e2",
    });
  });
});

describe("HomeScreen", () => {
  it("features the title in progress with Resume and Details, and the rest under Also in progress", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 10 };
    const movie = item("movie", { metadata: { ...meta, title: "Sprite Fright" } });
    const other = item("movie", { metadata: { ...meta, title: "Charge" } });
    const show = item("show", { metadata: { ...meta, title: "Caminandes" } });
    const s = await browsing({
      [`GET /profiles/${PROFILE}/home`]: {
        rows: [
          {
            kind: "continue_watching",
            entries: [
              { item: movie, watchState: state(movie.id, { positionMs: 3 * 60000 }) },
              { item: other, watchState: state(other.id, { positionMs: 60000 }) },
            ],
          },
          { kind: "recently_added", entries: [{ item: show }] },
        ],
      },
    });
    const { pushes } = renderScreen(s.model, createElement(HomeScreen, { params: {} }));
    await screen.findByText("Sprite Fright");
    // Resume holds focus at launch, and the Play key does what it does.
    await waitFor(() => {
      dispatch("play");
      expect(pushes).toEqual([{ route: "player", params: { id: movie.id } }]);
    });
    pushes.length = 0;
    expect(screen.getByText("Continue watching")).toBeTruthy();
    expect(screen.getByText("7m left")).toBeTruthy();
    expect(screen.getByText("Also in progress")).toBeTruthy();
    expect(screen.getByText("Charge")).toBeTruthy();
    expect(screen.getByText("Recently added")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Resume" }));
    fireEvent.click(screen.getByRole("button", { name: "Details" }));
    fireEvent.click(screen.getByRole("button", { name: /^Caminandes(,|$)/ }));
    expect(pushes).toEqual([
      { route: "player", params: { id: movie.id } },
      { route: "detail", params: { id: movie.id } },
      { route: "detail", params: { id: show.id } },
    ]);
    expect(document.documentElement.dataset.ready).toBe("home");
  });

  it("gives Resume focus when it comes back after an empty Home held focus", async () => {
    const empty = await browsing({ [`GET /profiles/${PROFILE}/home`]: { rows: [] } });
    renderScreen(empty.model, createElement(HomeScreen, { params: {} }));
    await waitFor(() => expect(document.documentElement.dataset.ready).toBe("home"));
    // An empty Home given focus back holds it on its page, a group no control is in.
    act(() => {
      setFocus("home-page");
    });
    cleanup();
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    const s = await browsing({
      [`GET /profiles/${PROFILE}/home`]: {
        rows: [
          {
            kind: "continue_watching",
            entries: [{ item: movie, watchState: state(movie.id, { positionMs: 60000 }) }],
          },
        ],
      },
    });
    const { pushes } = renderScreen(s.model, createElement(HomeScreen, { params: {} }));
    await screen.findByText("Sprite Fright");
    await waitFor(() => {
      dispatch("play");
      expect(pushes).toEqual([{ route: "player", params: { id: movie.id } }]);
    });
  });

  it("marks itself ready again when shown again, reading its rows again only after a change", async () => {
    let rows = 0;
    const s = await browsing({
      [`GET /profiles/${PROFILE}/home`]: () => {
        rows++;
        return { rows: [] };
      },
    });
    // The shell hides a tab's content under the screens pushed over it.
    let show!: (shown: boolean) => void;
    function Host() {
      const [shown, setShown] = useState(true);
      show = setShown;
      return createElement(
        ShownContext.Provider,
        { value: shown },
        createElement(HomeScreen, { params: {} }),
      );
    }
    renderScreen(s.model, createElement(Host));
    await screen.findByText("Nothing here yet.");
    const ready = () => document.documentElement.dataset.ready;
    expect(ready()).toBe("home");
    act(() => show(false));
    expect(ready()).toBeUndefined();
    act(() => show(true));
    expect(ready()).toBe("home");
    expect(rows).toBe(1);

    act(() => show(false));
    act(() => s.model.announce({ id: "a-title" }));
    await new Promise((r) => setTimeout(r, 20));
    expect(rows).toBe(1);
    act(() => show(true));
    await waitFor(() => expect(rows).toBe(2));
  });

  it("says when there is nothing to show", async () => {
    const s = await browsing({ [`GET /profiles/${PROFILE}/home`]: { rows: [] } });
    renderScreen(s.model, createElement(HomeScreen, { params: {} }));
    await screen.findByText("Nothing here yet.");
  });
});
