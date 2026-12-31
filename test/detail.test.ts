import { cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { createElement } from "react";
import { describe, expect, it, vi } from "vitest";
import {
  audioLabel,
  detailStep,
  episodeLine,
  fileSize,
  loadDetail,
  neighbors,
  playFile,
  playableHeading,
  ratingOf,
  relatedLine,
  seasonTile,
  seasonTitle,
  anyShow,
  shows,
  subtitleLabel,
  toggleWatched,
  videoLine,
  withYear,
  type Detail,
  type MediaFile,
  type Track,
} from "../src/shared/app/detail";
import { dispatch } from "../src/xbox/nav";
import { DetailScreen } from "../src/xbox/screens/detail";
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
  type Answer,
  type Call,
} from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;
const none = () => {};
const PROGRESS = `/profiles/${PROFILE}/show-progress`;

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
    const d = await loadDetail(s.ctx, movie.id, none);
    expect(d.item).toEqual(movie);
    expect(d.related?.next).toEqual(next);
    expect(detailStep(d)).toBe(10);
    // Files the server cannot list leave the page without its specs.
    expect(d.files).toEqual([]);
  });

  it("reads, in one list of states, the steps of a movie's collection items and neighbors", async () => {
    const movie = item("movie");
    const sibling = item("movie");
    const unseen = item("movie");
    const next = item("movie");
    const s = fakeServer({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: notFound,
      [`GET /items/${movie.id}/related`]: {
        collections: [{ collection: { id: "c1", name: "Sprites" }, items: [sibling, unseen] }],
        next,
      },
      [`GET ${STATES}`]: page([
        state(sibling.id, { watched: true, watchStep: 100 }),
        state(next.id, { positionMs: 5000, watchStep: 35 }),
      ]),
    });
    const d = await loadDetail(s.ctx, movie.id, none);
    expect([sibling, unseen, next].map((i) => d.steps?.get(i.id))).toEqual([100, 0, 35]);
    expect(s.to(STATES)).toHaveLength(1);
  });

  it("derives the steps of related titles from a server that sends no watchStep", async () => {
    const movie = item("movie");
    const watched = item("movie");
    const half = item("movie", {
      metadata: { provider: "tmdb", status: "matched", runtimeMinutes: 10 },
    });
    const unseen = item("movie");
    const show = item("show");
    const s = fakeServer({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: notFound,
      [`GET /items/${movie.id}/related`]: {
        collections: [
          { collection: { id: "c1", name: "Sprites" }, items: [watched, half, unseen, show] },
        ],
      },
      [`GET ${STATES}`]: page([
        state(watched.id, { watched: true }),
        state(half.id, { positionMs: 300000 }),
      ]),
      [`GET ${PROGRESS}`]: page([
        {
          showId: show.id,
          seasons: 1,
          episodes: 4,
          unwatched: 1,
          inProgress: true,
          seasonProgress: [],
        },
      ]),
    });
    const d = await loadDetail(s.ctx, movie.id, none);
    expect([watched, half, unseen, show].map((i) => d.steps?.get(i.id))).toEqual([100, 50, 0, 75]);
  });

  it("reads the steps of an episode's neighbors", async () => {
    const ep = item("episode");
    const next = item("episode");
    const previous = item("episode");
    const s = fakeServer({
      [`GET /items/${ep.id}`]: ep,
      [`GET ${STATES}/${ep.id}`]: notFound,
      [`GET /items/${ep.id}/related`]: { collections: [], next, previous },
      [`GET ${STATES}`]: page([state(previous.id, { watched: true, watchStep: 100 })]),
    });
    const d = await loadDetail(s.ctx, ep.id, none);
    expect([next, previous].map((i) => d.steps?.get(i.id))).toEqual([0, 100]);
  });

  it("reads no states for a page with nothing related", async () => {
    const movie = item("movie");
    const s = fakeServer({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: notFound,
      [`GET /items/${movie.id}/related`]: { collections: [] },
    });
    const d = await loadDetail(s.ctx, movie.id, none);
    expect(d.steps?.size ?? 0).toBe(0);
    expect(s.to(STATES)).toHaveLength(0);
  });

  it("leaves out the steps it cannot read, reporting them", async () => {
    const movie = item("movie");
    const next = item("movie");
    const s = fakeServer({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: notFound,
      [`GET /items/${movie.id}/related`]: { collections: [], next },
      [`GET ${STATES}`]: () => json({ message: "boom" }, 500),
      "GET /media-files": page([]),
    });
    const report = vi.fn();
    const d = await loadDetail(s.ctx, movie.id, report);
    expect(d.related?.next).toEqual(next);
    expect(d.steps).toBeUndefined();
    expect(report.mock.calls).toEqual([["detail.steps", expect.objectContaining({ status: 500 })]]);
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
    const d = await loadDetail(s.ctx, movie.id, none);
    expect(d.files).toEqual([f]);
    expect(s.to("/media-files")[0].query.get("itemId")).toBe(movie.id);
  });

  it("shows a movie whose related titles and files the server cannot read, reporting each", async () => {
    const movie = item("movie");
    const s = fakeServer({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: notFound,
      [`GET /items/${movie.id}/related`]: () => json({ message: "boom" }, 500),
      "GET /media-files": () => json({ message: "boom" }, 503),
    });
    const report = vi.fn();
    const d = await loadDetail(s.ctx, movie.id, report);
    expect(d.related).toBeUndefined();
    expect(d.files).toEqual([]);
    expect(detailStep(d)).toBe(0);
    expect(report.mock.calls).toEqual([
      ["detail.related", expect.objectContaining({ status: 500 })],
      ["detail.files", expect.objectContaining({ status: 503 })],
    ]);
  });

  it("picks a show's Play by its seasons' numbers, from a server without one show's progress", async () => {
    const show = item("show");
    const specials = item("season", { seasonNumber: 0, parentId: show.id });
    const s1 = item("season", { seasonNumber: 1, parentId: show.id });
    const a = item("episode", { episodeNumber: 1, parentId: s1.id });
    const b = item("episode", { episodeNumber: 1, parentId: specials.id });
    const s = fakeServer({
      [`GET /items/${show.id}`]: show,
      "GET /items": (c) =>
        c.query.get("kind") === "season"
          ? page([specials, s1])
          : page(c.query.get("parentId") === s1.id ? [a] : [b]),
      [`GET ${STATES}`]: page([state(a.id, { watched: true })]),
    });
    const d = await loadDetail(s.ctx, show.id, none);
    expect(d.target).toEqual({ episode: a, resume: false });
  });

  it("reads a show's every episode and state, from a server without one show's progress", async () => {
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
    const d = await loadDetail(s.ctx, show.id, none);
    expect(s.to(`${PROGRESS}/${show.id}`)).toHaveLength(1);
    expect(d.seasons.map((x) => x.id)).toEqual([s1.id, specials.id]);
    expect(d.episodes.map((x) => x.id)).toEqual([e1.id, e2.id, sp.id]);
    expect(s.to(STATES)[0].query.get("parentId")).toBe(show.id);
    expect(d.target).toEqual({ episode: e2, resume: false });
    // One of three watched.
    expect(detailStep(d)).toBe(35);
    expect(seasonTile(d, s1)).toEqual({ count: 2, first: e1, step: 50, line: "2 episodes" });
  });

  describe("a show from its progress", () => {
    const show = item("show", {
      metadata: { provider: "tmdb", status: "matched", runtimeMinutes: 30 },
    });
    const dated = {
      provider: "tmdb" as const,
      status: "matched" as const,
      releaseDate: "2019-04-01",
    };
    const s1 = item("season", { seasonNumber: 1, parentId: show.id, metadata: dated });
    const s2 = item("season", { seasonNumber: 2, parentId: show.id, metadata: dated });
    const s3 = item("season", { seasonNumber: 3, parentId: show.id });
    const sp = item("season", { seasonNumber: 0, parentId: show.id, metadata: dated });
    const ep = (season: typeof s1, n: number) =>
      item("episode", { seasonNumber: season.seasonNumber, episodeNumber: n, parentId: season.id });
    const [e21, e22, e31, x1] = [ep(s2, 1), ep(s2, 2), ep(s3, 1), ep(sp, 1)];
    const progress = (o: object) => ({
      showId: show.id,
      seasons: 4,
      episodes: 4,
      unwatched: 3,
      inProgress: true,
      watchStep: 25,
      seasonProgress: [
        { seasonId: s1.id, episodes: 0, unwatched: 0, inProgress: false, watchStep: 100 },
        { seasonId: s2.id, episodes: 2, unwatched: 1, inProgress: true, watchStep: 50 },
        { seasonId: s3.id, episodes: 1, unwatched: 1, inProgress: false, watchStep: 0 },
        { seasonId: sp.id, episodes: 1, unwatched: 1, inProgress: false, watchStep: 0 },
      ],
      ...o,
    });
    const routes = (o: object, more: Record<string, Answer> = {}) => ({
      [`GET /items/${show.id}`]: show,
      "GET /items": (c: Call) =>
        c.query.get("kind") === "season"
          ? page([sp, s3, s2, s1])
          : page([e22, e21, e31, x1].filter((e) => e.parentId === c.query.get("parentId"))),
      [`GET ${PROGRESS}/${show.id}`]: progress(o),
      [`GET ${STATES}`]: page([]),
      [`PUT ${STATES}/batch`]: null,
      ...more,
    });
    const listed = (s: ReturnType<typeof fakeServer>) =>
      s.to("/items").map((c) => c.query.get("parentId") + ":" + c.query.get("kind"));

    it("reads its seasons, the episode Play resumes and its state, and no other episode", async () => {
      const s = fakeServer(
        routes(
          { nextEpisodeId: e22.id },
          {
            [`GET /items/${e22.id}`]: e22,
            [`GET ${STATES}/${e22.id}`]: state(e22.id, { positionMs: 60000 }),
          },
        ),
      );
      const d = await loadDetail(s.ctx, show.id, none);
      // Season 3 has no year of its own, so its first episode gives it.
      expect(listed(s)).toEqual([`${show.id}:season`, `${s3.id}:episode`]);
      expect(s.to(STATES)).toEqual([]);
      expect(d.seasons.map((x) => x.id)).toEqual([s1.id, s2.id, s3.id, sp.id]);
      expect(d.target).toEqual({ episode: e22, resume: true });
      expect(d.states.get(e22.id)?.positionMs).toBe(60000);
      expect(detailStep(d)).toBe(25);
      // Each season's line takes the show's runtime.
      expect(seasonTile(d, s1)).toEqual({
        count: 0,
        first: undefined,
        step: 100,
        line: "30m · 2019",
      });
      expect(seasonTile(d, s2)).toEqual({
        count: 2,
        first: undefined,
        step: 50,
        line: "30m · 2 episodes · 2019",
      });
      expect(seasonTile(d, s3)).toEqual({ count: 1, first: e31, step: 0, line: "30m · 1 episode" });
      await toggleWatched(s.ctx, d);
      expect(s.calls.at(-1)?.body).toEqual({ itemIds: [show.id], watched: true });
    });

    it("plays the first episode from the start when it has no next one, as with every one watched", async () => {
      const s = fakeServer(routes({ unwatched: 0, inProgress: false, watchStep: 100 }));
      const d = await loadDetail(s.ctx, show.id, none);
      // Season 2 is the first with an episode.
      expect(listed(s)).toEqual([`${show.id}:season`, `${s2.id}:episode`, `${s3.id}:episode`]);
      expect(d.target).toEqual({ episode: e21, resume: false });
      expect(s.calls.filter((c) => c.path.startsWith(STATES))).toEqual([]);
    });

    it("reads the first episode of each season with no runtime of its own when the show has none", async () => {
      const untimed = { ...show, metadata: undefined };
      const timed = (e: typeof e21) => ({
        ...e,
        metadata: { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 20 },
      });
      const s = fakeServer(
        routes(
          { nextEpisodeId: e22.id },
          {
            [`GET /items/${show.id}`]: untimed,
            "GET /items": (c: Call) =>
              c.query.get("kind") === "season"
                ? page([sp, s3, s2, s1])
                : page(
                    [e22, e21, e31, x1]
                      .filter((e) => e.parentId === c.query.get("parentId"))
                      .map(timed),
                  ),
            [`GET /items/${e22.id}`]: e22,
            [`GET ${STATES}/${e22.id}`]: notFound,
          },
        ),
      );
      const d = await loadDetail(s.ctx, show.id, none);
      expect(listed(s)).toEqual([
        `${show.id}:season`,
        `${s2.id}:episode`,
        `${s3.id}:episode`,
        `${sp.id}:episode`,
      ]);
      expect(d.episodes[0]).toEqual(timed(e21));
      expect(d.target).toEqual({ episode: e22, resume: false });
      expect(seasonTile(d, s2).line).toBe("20m · 2 episodes · 2019");
      expect(seasonTile(d, s3).line).toBe("20m · 1 episode");
    });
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
    const d = await loadDetail(s.ctx, ep.id, none);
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

describe("shows", () => {
  const show = item("show");
  const season = item("season", { parentId: show.id });
  const other = item("season", { parentId: show.id });
  const episode = item("episode", { parentId: season.id, showId: show.id });
  const sibling = item("episode", { parentId: season.id, showId: show.id });
  const later = item("episode", { parentId: other.id, showId: show.id });
  const movie = item("movie");
  const page = (o: Partial<Detail>): Detail => ({
    item: movie,
    seasons: [],
    episodes: [],
    files: [],
    states: new Map(),
    ...o,
  });
  const played = (e: typeof episode) => ({ id: e.id, showId: show.id });

  it("names the page's own title, the episodes it lists and the show and season it is in", () => {
    expect(shows(page({}), { id: movie.id })).toBe(true);
    expect(shows(page({ item: show }), played(later))).toBe(true);
    expect(shows(page({ item: season, show, episodes: [episode, sibling] }), played(sibling))).toBe(
      true,
    );
    expect(shows(page({ item: episode, show, season }), { id: season.id, showId: show.id })).toBe(
      true,
    );
    expect(shows(page({ item: episode, show, season }), { id: show.id })).toBe(true);
  });

  it("names on a show's page from its progress a title named without its show, as another device's watch of an episode", () => {
    const progress = { showId: show.id, seasons: 2, episodes: 3, unwatched: 3, inProgress: false };
    expect(shows(page({ item: show, progress, episodes: [episode] }), { id: later.id })).toBe(true);
    // Without its progress, a show's page lists every episode.
    expect(shows(page({ item: show, episodes: [episode] }), { id: later.id })).toBe(false);
  });

  it("names as any show's on a show's page from its progress only a title it lists named without its show", () => {
    const progress = { showId: show.id, seasons: 2, episodes: 3, unwatched: 3, inProgress: false };
    const fromProgress = page({ item: show, progress, episodes: [episode] });
    expect(anyShow(fromProgress, { id: later.id })).toBe(true);
    expect(anyShow(fromProgress, { id: episode.id })).toBe(false);
    expect(anyShow(fromProgress, { id: show.id })).toBe(false);
    expect(anyShow(fromProgress, played(later))).toBe(false);
    expect(anyShow(page({ item: show, episodes: [episode] }), { id: later.id })).toBe(false);
  });

  it("names a title related to the page: a collection's, the next or the previous", () => {
    const related = {
      collections: [{ collection: { id: "c1", name: "Sprites" }, items: [movie] }],
      next: episode,
      previous: sibling,
    } as Detail["related"];
    const p = page({ item: item("movie"), related });
    for (const i of [movie, episode, sibling]) expect(shows(p, { id: i.id })).toBe(true);
    expect(shows(p, { id: later.id })).toBe(false);
  });

  it("leaves out titles the page does not show", () => {
    expect(shows(page({}), { id: item("movie").id })).toBe(false);
    expect(shows(page({ item: season, show, episodes: [episode] }), played(later))).toBe(false);
    expect(shows(page({ item: episode, show, season }), played(sibling))).toBe(false);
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
    expect(playFile({ item: movie, files: [large, small], states: new Map() })).toBe(small);
  });

  it("plays the edition the saved position belongs to", () => {
    const movie = item("movie", {
      editions: [
        { id: "e1", name: "Theatrical", isDefault: true, copies: [{ mediaFileId: small.id }] },
        { id: "e2", name: "Extended", isDefault: false, copies: [{ mediaFileId: large.id }] },
      ],
    });
    const at = (w?: ReturnType<typeof state>) =>
      playFile({ item: movie, files: [small, large], states: new Map(w ? [[movie.id, w]] : []) });
    expect(at(state(movie.id, { positionMs: 1000, editionId: "e2" }))).toBe(large);
    // Not in progress, the default.
    expect(at(state(movie.id, { editionId: "e2" }))).toBe(small);
    expect(at()).toBe(small);
  });

  it("plays the edition chosen over the one preselected", () => {
    const movie = item("movie", {
      editions: [
        { id: "e1", name: "Theatrical", isDefault: true, copies: [{ mediaFileId: small.id }] },
        { id: "e2", name: "Extended", isDefault: false, copies: [{ mediaFileId: large.id }] },
      ],
    });
    const d = { item: movie, files: [small, large], states: new Map() };
    expect(playFile(d, "e2")).toBe(large);
    expect(playFile(d, "gone")).toBe(small);
  });

  it("plays the largest file when the editions are not known", () => {
    expect(playFile({ item: item("movie"), files: [small, large], states: new Map() })).toBe(large);
    expect(playFile({ item: item("movie"), files: [], states: new Map() })).toBeUndefined();
  });

  it("names audio by language and sound", () => {
    expect(audioLabel(track("audio", { language: "eng", channels: 6 }))).toBe("English · 5.1");
    expect(audioLabel(track("audio", { language: "und", channels: 2 }))).toBe("Stereo");
    expect(audioLabel(track("audio", { channels: 3 }))).toBe("3 ch");
    expect(audioLabel(track("audio", { codec: "aac" }))).toBe("AAC");
  });

  it("names subtitles by language and title, never repeating the language", () => {
    const sub = (o: Partial<Track>) => subtitleLabel(track("subtitle", o));
    expect(sub({ language: "eng", title: "English SDH" })).toBe("English SDH");
    expect(sub({ language: "eng", title: "English" })).toBe("English");
    expect(sub({ language: "eng", title: "Commentary" })).toBe("English Commentary");
    expect(sub({ language: "spa", title: "Spanish (Latin America)" })).toBe(
      "Spanish (Latin America)",
    );
    expect(sub({ language: "eng" })).toBe("English");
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

  it("sizes a file that rounds up to a thousand of a unit in the next unit", () => {
    expect(fileSize(999_960)).toBe("1.0 MB");
    expect(fileSize(999_960_000)).toBe("1.0 GB");
    expect(fileSize(999_949_999)).toBe("999.9 MB");
    expect(fileSize(999_960_000_000)).toBe("1.0 TB");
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

describe("headings", () => {
  const meta = { provider: "tmdb" as const, status: "matched" as const, runtimeMinutes: 30 };
  const show = item("show", {
    parsedTitle: "The Show",
    metadata: { ...meta, contentRating: "TV-14" },
  });
  const season = item("season", { seasonNumber: 1, parsedTitle: "S1" });
  const ep = item("episode", {
    seasonNumber: 1,
    episodeNumber: 5,
    parsedTitle: "The Pilot",
    metadata: { ...meta, releaseDate: "2024-03-01", contentRating: "TV-Y" },
  });
  const movie = item("movie", {
    parsedTitle: "Charge",
    parsedYear: 1999,
    metadata: { ...meta, runtimeMinutes: 100, contentRating: "R" },
  });
  const d = (i: typeof ep, o: Partial<Detail> = {}): Detail => ({
    item: i,
    seasons: [],
    episodes: [],
    files: [],
    states: new Map(),
    ...o,
  });

  it("rates a movie by its own rating and an episode or season by its show's", () => {
    expect(ratingOf(movie)).toBe("R");
    expect(ratingOf(ep, show)).toBe("TV-14");
    expect(ratingOf(ep)).toBe("TV-Y");
  });

  it("heads an episode with its show and season, a movie with its year", () => {
    expect(playableHeading(d(ep, { show, season }))).toEqual({
      eyebrow: [show, season],
      title: "5. The Pilot",
      facts: expect.stringMatching(/^30m · /),
    });
    expect(playableHeading(d(movie))).toEqual({ title: "Charge (1999)", facts: "1h 40m" });
  });

  it("lists Next, then Previous, each titled plainly even for an episode", () => {
    const related = { collections: [], next: ep, previous: movie };
    expect(neighbors(d(ep, { related }))).toEqual([
      { heading: "Next episode", item: ep },
      { heading: "Previous episode", item: movie },
    ]);
    expect(neighbors(d(movie, { related: { collections: [], previous: movie } }))).toEqual([
      { heading: "Previous film", item: movie },
    ]);
    expect(neighbors(d(movie))).toEqual([]);
  });

  it("lines a related movie by runtime and year, and an episode by what is left of it", () => {
    expect(relatedLine(movie)).toBe("1h 40m · 1999");
    expect(episodeLine(ep, state(ep.id, { positionMs: 12 * 60000 }))).toMatch(/ · 18m left$/);
    expect(episodeLine(ep, undefined)).not.toMatch(/left/);
  });
});

describe("DetailScreen", () => {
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

  it("says how this device would play the title on its Video row", async () => {
    const movie = item("movie", { metadata: { ...meta, title: "Sprite Fright" } });
    let asked: unknown;
    const s = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([file("0190a000-0000-7000-8000-0000000000f1", 4_250_000_000, UHD)]),
      [`POST /items/${movie.id}/playability`]: (c) => (
        (asked = c.body),
        {
          verdict: "remux",
          negotiated: { verdict: "remux", width: 1920, height: 1080, bitrate: 8e6 },
        }
      ),
    });
    renderScreen(s.model, createElement(DetailScreen, { params: { id: movie.id } }));
    expect(await screen.findByText("4K HDR10 · HEVC · Remux on this device")).toBeTruthy();
    expect(Object.keys(asked as object).sort()).toEqual([
      "audioRoute",
      "decoder",
      "display",
      "network",
    ]);
  });

  it("resumes and starts over a movie in the edition its position was saved in", async () => {
    const movie = item("movie", {
      metadata: { ...meta, title: "Sprite Fright" },
      editions: [
        { id: "e1", name: "Theatrical", isDefault: true, copies: [] },
        { id: "e2", name: "Extended", isDefault: false, copies: [] },
      ],
    });
    const s = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: state(movie.id, { positionMs: 60000, editionId: "e2" }),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
    });
    const { pushes } = renderScreen(
      s.model,
      createElement(DetailScreen, { params: { id: movie.id } }),
    );
    fireEvent.click(await screen.findByRole("button", { name: "Resume" }));
    fireEvent.click(screen.getByRole("button", { name: "Start over" }));
    expect(pushes).toEqual([
      { route: "player", params: { id: movie.id, edition: "e2" } },
      { route: "player", params: { id: movie.id, positionMs: "0", edition: "e2" } },
    ]);
  });

  it("marks a title started on a server without its step by its share of the runtime", async () => {
    const movie = item("movie", { metadata: meta });
    const season = item("season", { seasonNumber: 1 });
    const ep = item("episode", { seasonNumber: 1, parentId: season.id, metadata: meta });
    const s = await browsing({
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: state(movie.id, { positionMs: 3 * 60000 }),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
      [`GET /items/${season.id}`]: season,
      "GET /items": page([ep]),
      [`GET ${STATES}`]: page([state(ep.id, { positionMs: 4 * 60000 })]),
    });
    renderScreen(s.model, createElement(DetailScreen, { params: { id: movie.id } }));
    expect(await screen.findByLabelText("30% watched")).toBeTruthy();
    cleanup();
    renderScreen(s.model, createElement(DetailScreen, { params: { id: season.id } }));
    expect(await screen.findByLabelText("40% watched")).toBeTruthy();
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
      createElement(DetailScreen, { params: { id: season.id } }),
    );
    await screen.findByText("1. Llama Drama");
    expect(screen.getByText("Season 1")).toBeTruthy();
    expect(screen.getByText("S1 E2 · Gran Dillama")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Play" }));
    fireEvent.click(screen.getByRole("button", { name: /^2\. Gran Dillama(,|$)/ }));
    fireEvent.click(screen.getByRole("button", { name: /^Caminandes(,|$)/ }));
    expect(pushes).toEqual([
      { route: "player", params: { id: e2.id, positionMs: "0" } },
      { route: "detail", params: { id: e2.id } },
      { route: "detail", params: { id: show.id } },
    ]);
  });
});
