import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { createElement } from "react";
import { afterEach, describe, expect, it } from "vitest";
import {
  audioLabel,
  detailStep,
  fileSize,
  loadDetail,
  playFile,
  seasonTitle,
  toggleWatched,
  videoLine,
  withYear,
  type MediaFile,
  type Track,
} from "../src/shared/app/detail";
import { dispatch } from "../src/xbox/nav";
import { DetailScreen, SeasonScreen } from "../src/xbox/screens/detail";
import {
  PROFILE,
  browsing,
  fakeServer,
  item,
  json,
  notFound,
  page,
  renderScreen,
  state,
} from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;

let streams = 0;
const track = (kind: Track["kind"], o: Partial<Track> = {}): Track => ({
  id: `0190a000-0000-7000-8000-1${String(++streams).padStart(11, "0")}`,
  streamIndex: streams,
  kind,
  codec: kind === "video" ? "hevc" : kind === "audio" ? "eac3" : "subrip",
  isDefault: false,
  forced: false,
  isForced: false,
  ...o,
});

const file = (
  id: string,
  sizeBytes: number,
  tracks: Track[] = [],
  bitrate?: number,
): MediaFile => ({
  id,
  path: `/media/${id}.mkv`,
  sizeBytes,
  bitrate,
  fileModifiedAt: "2026-01-01T00:00:00Z",
  tracks,
  chapters: [],
  createdAt: "2026-01-01T00:00:00Z",
  modifiedAt: "2026-01-01T00:00:00Z",
});

const UHD = [
  track("video", { width: 3840, height: 2160, hdrFormat: "hdr10" }),
  track("audio", { language: "eng", channels: 6, isDefault: true }),
  track("subtitle", { language: "eng" }),
];

describe("loadDetail", () => {
  it("reads a movie with its own state and what relates to it", async () => {
    const movie = item("movie");
    const next = item("movie");
    const s = fakeServer({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: state(movie.id, { positionMs: 5000, watchStep: 10 }),
      [`GET /items/${movie.id}/related`]: { collections: [], next },
    });
    const d = await loadDetail(s.ctx, movie.id);
    expect(d.item).toEqual(movie);
    expect(d.related?.next).toEqual(next);
    expect(detailStep(d)).toBe(10);
    // Files the server cannot list leave the page without its specs.
    expect(d.files).toEqual([]);
  });

  it("reads a movie's files", async () => {
    const movie = item("movie");
    const f = file("0190a000-0000-7000-8000-0000000000f1", 1e9, UHD);
    const s = fakeServer({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: notFound,
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([f]),
    });
    const d = await loadDetail(s.ctx, movie.id);
    expect(d.files).toEqual([f]);
    expect(s.to("/media-files")[0].query.get("itemId")).toBe(movie.id);
  });

  it("shows a movie whose related titles the server cannot read", async () => {
    const movie = item("movie");
    const s = fakeServer({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: notFound,
      [`GET /items/${movie.id}/related`]: () => json({ message: "boom" }, 500),
    });
    const d = await loadDetail(s.ctx, movie.id);
    expect(d.related).toBeUndefined();
    expect(detailStep(d)).toBe(0);
  });

  it("reads a show's seasons, specials last, its episodes in play order, and their states", async () => {
    const show = item("show");
    const specials = item("season", { seasonNumber: 0, parentId: show.id });
    const s1 = item("season", { seasonNumber: 1, parentId: show.id });
    const e2 = item("episode", { seasonNumber: 1, episodeNumber: 2, parentId: s1.id });
    const e1 = item("episode", { seasonNumber: 1, episodeNumber: 1, parentId: s1.id });
    const sp = item("episode", { seasonNumber: 0, episodeNumber: 1, parentId: specials.id });
    const s = fakeServer({
      [`GET /items/${show.id}`]: show,
      "GET /items": (c) =>
        c.query.get("kind") === "season"
          ? page([specials, s1])
          : page(c.query.get("parentId") === s1.id ? [e2, e1] : [sp]),
      [`GET ${STATES}`]: page([state(e1.id, { watched: true })]),
    });
    const d = await loadDetail(s.ctx, show.id);
    expect(d.seasons.map((x) => x.id)).toEqual([s1.id, specials.id]);
    expect(d.episodes.map((x) => x.id)).toEqual([e1.id, e2.id, sp.id]);
    expect(s.to(STATES)[0].query.get("parentId")).toBe(show.id);
    // One of three watched.
    expect(detailStep(d)).toBe(35);
  });

  it("reads an episode's season and show", async () => {
    const show = item("show");
    const season = item("season", { parentId: show.id, seasonNumber: 1 });
    const ep = item("episode", { parentId: season.id, showId: show.id });
    const s = fakeServer({
      [`GET /items/${ep.id}`]: ep,
      [`GET /items/${season.id}`]: season,
      [`GET /items/${show.id}`]: show,
      [`GET ${STATES}/${ep.id}`]: state(ep.id, { watched: true }),
      [`GET /items/${ep.id}/related`]: { collections: [] },
    });
    const d = await loadDetail(s.ctx, ep.id);
    expect(d.season).toEqual(season);
    expect(d.show).toEqual(show);
    expect(detailStep(d)).toBe(100);
  });
});

describe("toggleWatched", () => {
  const movie = item("movie");
  const d = (w?: ReturnType<typeof state>) => ({
    item: movie,
    seasons: [],
    episodes: [],
    files: [],
    states: new Map(w ? [[movie.id, w]] : []),
  });
  const routes = { [`PUT ${STATES}/batch`]: null };

  it("marks a title in progress watched", async () => {
    const s = fakeServer(routes);
    await toggleWatched(s.ctx, d(state(movie.id, { positionMs: 60000, watchStep: 20 })));
    expect(s.calls[0].body).toEqual({ itemIds: [movie.id], watched: true });
  });

  it("marks a watched title unwatched", async () => {
    const s = fakeServer(routes);
    await toggleWatched(s.ctx, d(state(movie.id, { watched: true, watchStep: 100 })));
    expect(s.calls[0].body).toEqual({ itemIds: [movie.id], watched: false });
  });
});

describe("specs", () => {
  const small = file("0190a000-0000-7000-8000-0000000000f1", 2e8);
  const large = file("0190a000-0000-7000-8000-0000000000f2", 9e8);

  it("plays the default edition's first copy on disk", () => {
    const movie = item("movie", {
      editions: [
        { id: "e1", name: "Theatrical", isDefault: false, copies: [{ mediaFileId: large.id }] },
        {
          id: "e2",
          name: "Director's Cut",
          isDefault: true,
          copies: [{ mediaFileId: large.id, unavailable: true }, { mediaFileId: small.id }],
        },
      ],
    });
    expect(playFile({ item: movie, files: [large, small] })).toBe(small);
  });

  it("plays the largest file when the editions are not known", () => {
    expect(playFile({ item: item("movie"), files: [small, large] })).toBe(large);
    expect(playFile({ item: item("movie"), files: [] })).toBeUndefined();
  });

  it("names audio by language and sound", () => {
    expect(audioLabel(track("audio", { language: "eng", channels: 6 }))).toBe("English · 5.1");
    expect(audioLabel(track("audio", { language: "und", channels: 2 }))).toBe("Stereo");
    expect(audioLabel(track("audio", { channels: 3 }))).toBe("3 ch");
    expect(audioLabel(track("audio", { codec: "aac" }))).toBe("AAC");
  });

  it("describes the video of a file", () => {
    expect(videoLine(file("f", 1, UHD, 38_000_000))).toBe("4K HDR10 · HEVC · 38 Mb/s");
    expect(
      videoLine(file("f", 1, [track("video", { width: 720, height: 480, codec: "mpeg2video" })])),
    ).toBe("480p · MPEG2VIDEO");
    expect(videoLine(file("f", 1, [track("audio")]))).toBeUndefined();
  });

  it("sizes files in decimal units", () => {
    expect(fileSize(512)).toBe("512 B");
    expect(fileSize(110_600_000)).toBe("110.6 MB");
    expect(fileSize(4_250_000_000)).toBe("4.3 GB");
  });
});

describe("titles", () => {
  it("names seasons by number, specials by their own name", () => {
    expect(seasonTitle(item("season", { seasonNumber: 2, parsedTitle: "S2" }))).toBe("Season 2");
    expect(seasonTitle(item("season", { seasonNumber: 0, parsedTitle: "Specials" }))).toBe(
      "Specials",
    );
  });

  it("adds the year when known, from the release date when not parsed", () => {
    const m = { provider: "tmdb" as const, status: "matched" as const, releaseDate: "2021-09-29" };
    expect(withYear(item("movie", { parsedTitle: "Sprite Fright", metadata: m }))).toBe(
      "Sprite Fright (2021)",
    );
    expect(withYear(item("movie", { parsedTitle: "Untitled" }))).toBe("Untitled");
  });
});

describe("DetailScreen", () => {
  afterEach(cleanup);
  const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 10 };

  it("resumes a movie in progress, starts it over, and marks it watched", async () => {
    const movie = item("movie", {
      parsedYear: 2021,
      metadata: { ...meta, title: "Sprite Fright" },
    });
    let w = state(movie.id, { positionMs: 3 * 60000, watchStep: 30 });
    const s = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => w,
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([file("0190a000-0000-7000-8000-0000000000f1", 4_250_000_000, UHD)]),
      [`PUT ${STATES}/batch`]: () => {
        w = state(movie.id, { watched: true, watchStep: 100 });
        return null;
      },
    });
    const { pushes } = renderScreen(
      s.model,
      createElement(DetailScreen, { params: { id: movie.id } }),
    );
    await screen.findByText("Sprite Fright (2021)");
    expect(screen.getByText("7m left")).toBeTruthy();
    // The format line and specs of the file Play uses.
    expect(screen.getByText("4K")).toBeTruthy();
    expect(screen.getAllByText("English · 5.1")).toHaveLength(2);
    expect(screen.getByText("4K HDR10 · HEVC")).toBeTruthy();
    expect(screen.getByText("4.3 GB")).toBeTruthy();
    // The Play key does what the page's Resume does, once the page's effects have registered it.
    await waitFor(() => expect(dispatch("play")).toBe(true));
    expect(pushes).toEqual([{ route: "player", params: { id: movie.id } }]);
    pushes.length = 0;
    fireEvent.click(screen.getByRole("button", { name: "Resume" }));
    fireEvent.click(screen.getByRole("button", { name: "Start over" }));
    expect(pushes).toEqual([
      { route: "player", params: { id: movie.id } },
      { route: "player", params: { id: movie.id, positionMs: "0" } },
    ]);
    fireEvent.click(screen.getByRole("button", { name: "Mark as watched" }));
    await screen.findByRole("button", { name: "Mark as unwatched" });
    expect(s.to(`${STATES}/batch`)[0].body).toEqual({ itemIds: [movie.id], watched: true });
    expect(screen.getByRole("button", { name: "Play" })).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Start over" })).toBeNull();
  });

  it("lists a season's episodes, Play naming the episode it plays", async () => {
    const show = item("show", { metadata: { ...meta, title: "Caminandes" } });
    const season = item("season", { seasonNumber: 1, parentId: show.id });
    const e1 = item("episode", {
      seasonNumber: 1,
      episodeNumber: 1,
      parentId: season.id,
      metadata: { ...meta, title: "Llama Drama" },
    });
    const e2 = item("episode", {
      seasonNumber: 1,
      episodeNumber: 2,
      parentId: season.id,
      metadata: { ...meta, title: "Gran Dillama" },
    });
    const s = await browsing({
      [`GET /items/${season.id}`]: season,
      [`GET /items/${show.id}`]: show,
      "GET /items": page([e1, e2]),
      [`GET ${STATES}`]: page([state(e1.id, { watched: true })]),
    });
    const { pushes } = renderScreen(
      s.model,
      createElement(SeasonScreen, { params: { id: season.id } }),
    );
    await screen.findByText("1. Llama Drama");
    expect(screen.getByText("Season 1")).toBeTruthy();
    expect(screen.getByText("S1 E2 · Gran Dillama")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Play" }));
    fireEvent.click(screen.getByRole("button", { name: "2. Gran Dillama" }));
    fireEvent.click(screen.getByRole("button", { name: "Caminandes" }));
    expect(pushes).toEqual([
      { route: "player", params: { id: e2.id, positionMs: "0" } },
      { route: "detail", params: { id: e2.id } },
      { route: "detail", params: { id: show.id } },
    ]);
  });
});
