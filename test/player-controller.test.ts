import type Hls from "hls.js";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { Snapshot } from "../src/shared/player/capabilities";
import {
  NO_WAY,
  PlayerController,
  SIDECAR_RETRY_MS,
  foreignLevels,
  type ControllerOptions,
} from "../src/shared/player/controller";
import { LONG_PAUSE_MS, THROUGHPUT_MS } from "../src/shared/player/playback";
import { fakeServer, json, type Answer, type Call } from "./support";

const BASE = "http://192.168.1.20:8096";
const SESSION = "0190a000-0000-7000-8000-000000000007";
const ITEM = "0190a000-0000-7000-8000-000000000005";
const POSITION = `PUT /playback/sessions/${SESSION}/position`;
const END = `DELETE /playback/sessions/${SESSION}`;

const stream = (over = {}) => ({
  sessionId: SESSION,
  mediaFileId: "0190a000-0000-7000-8000-000000000009",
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
  positionMs: 90_000,
  negotiated: { verdict: "direct_play", width: 1920, height: 1080, bitrate: 8_000_000 },
  rungs: [{ width: 1920, height: 1080, bitrate: 8_000_000, verdict: "direct_play" }],
  sidecars: [],
  ...over,
});
const hlsStream = (over = {}) =>
  stream({
    streamUrl: "/api/v2/streams/k/0/master.m3u8",
    streamKind: "hls",
    entry: { ...stream().entry, verdict: "video_transcode", videoAction: "convert" },
    bufferGoalSeconds: 120,
    auto: true,
    ...over,
  });

/** A <video> whose playback state the test sets; play and pause fire their events. */
function fakeVideo() {
  const v = document.createElement("video");
  const st = { paused: true, currentTime: 0, duration: NaN, readyState: 0, ended: false };
  Object.defineProperties(v, {
    paused: { get: () => st.paused },
    ended: { get: () => st.ended },
    currentTime: {
      get: () => st.currentTime,
      set: (x: number) => (st.currentTime = x),
    },
    duration: { get: () => st.duration },
    readyState: { get: () => st.readyState },
  });
  v.play = vi.fn(async () => {
    if (!st.paused) return;
    st.paused = false;
    v.dispatchEvent(new Event("play"));
  });
  v.pause = vi.fn(() => {
    if (st.paused) return;
    st.paused = true;
    v.dispatchEvent(new Event("pause"));
  });
  const fire = (e: string) => v.dispatchEvent(new Event(e));
  return { v, st, fire };
}

class FakeHls {
  static Events = {
    ERROR: "hlsError",
    MANIFEST_PARSED: "hlsManifestParsed",
    LEVEL_SWITCHED: "hlsLevelSwitched",
  };
  static made: FakeHls[] = [];
  handlers: Record<string, (e: string, d: unknown) => void> = {};
  levels: { height: number; bitrate: number; videoCodec?: string; audioCodec?: string }[] = [];
  startLevel = -1;
  loadLevel = -1;
  loadSource = vi.fn();
  attachMedia = vi.fn();
  startLoad = vi.fn();
  destroy = vi.fn();
  removeLevel = vi.fn((i: number) => this.levels.splice(i, 1));
  constructor(public config: Record<string, unknown>) {
    FakeHls.made.push(this);
  }
  on(e: string, fn: (e: string, d: unknown) => void) {
    this.handlers[e] = fn;
  }
}

const snap = { network: { discoveredLocally: true } } as unknown as Snapshot;

/** An answer held until the test gives it. */
function held() {
  let give!: (r: Response) => void;
  const p = new Promise<Response>((r) => (give = r));
  return { answer: () => p, give };
}

function setup(
  start: unknown,
  over: Partial<ControllerOptions> = {},
  answers: Record<string, Answer> = {},
) {
  const { api, calls } = fakeServer({
    "POST /playback/sessions": () => json(start, 201),
    [`GET /items/${ITEM}`]: () =>
      json({
        id: ITEM,
        kind: "episode",
        parsedTitle: "x",
        showTitle: "The Show",
        seasonNumber: 2,
        episodeNumber: 5,
        metadata: { title: "Pilot", runtimeMinutes: 42 },
      }),
    [POSITION]: null,
    [END]: null,
    ...answers,
  });
  const fetchText = vi.fn(async () => "WEBVTT\n\n00:00:01.000 --> 00:00:02.000\nHi");
  const report = vi.fn();
  const c = new PlayerController({
    api,
    base: BASE,
    profileId: "0190a000-0000-7000-8000-000000000002",
    itemId: ITEM,
    snapshot: async () => snap,
    fetchText,
    report,
    loadHls: async () => FakeHls as unknown as typeof Hls,
    hlsViaLibrary: async () => true,
    xbox: false,
    ...over,
  });
  const video = fakeVideo();
  return { c, calls, video, fetchText, report };
}

const keys = (calls: Call[]) => calls.map((c) => c.key);
const settle = () => vi.advanceTimersByTimeAsync(0);

beforeEach(() => {
  vi.useFakeTimers({
    toFake: ["setTimeout", "clearTimeout", "setInterval", "clearInterval", "Date"],
  });
  FakeHls.made = [];
  let n = 0;
  URL.createObjectURL = vi.fn(() => `blob:${BASE}/${++n}`);
  URL.revokeObjectURL = vi.fn();
});
afterEach(() => vi.useRealTimers());

describe("starting", () => {
  it("plays a file stream from the server's origin, moving to the start once it loads", async () => {
    const { c, calls, video } = setup(stream());
    await c.open(video.v);
    expect(video.v.getAttribute("src")).toBe(`${BASE}/api/v2/streams/k/0/file`);
    expect(FakeHls.made).toHaveLength(0);
    video.fire("loadedmetadata");
    expect(video.st.currentTime).toBe(90);
    expect(video.v.play).toHaveBeenCalled();
    expect(c.phase).toBe("playing");
    expect(calls.find((x) => x.key === "POST /playback/sessions")?.body).not.toHaveProperty(
      "positionMs",
    );
  });

  it("plays an HLS stream through hls.js at the start, on the negotiated rung", async () => {
    const { c, video } = setup(hlsStream());
    await c.open(video.v);
    const h = FakeHls.made[0];
    expect(h.config).toMatchObject({
      startPosition: 90,
      autoStartLoad: false,
      testBandwidth: false,
      maxBufferLength: 120,
      maxBufferSize: 0,
      backBufferLength: 60,
    });
    expect(h.loadSource).toHaveBeenCalledWith(`${BASE}/api/v2/streams/k/0/master.m3u8`);
    expect(h.attachMedia).toHaveBeenCalledWith(video.v);
    expect(video.v.getAttribute("src")).toBeNull();
    h.levels = [
      { height: 720, bitrate: 3e6 },
      { height: 1080, bitrate: 8e6 },
    ];
    h.handlers[FakeHls.Events.MANIFEST_PARSED]("", {});
    expect(h.startLevel).toBe(1);
    expect(h.startLoad).toHaveBeenCalledWith(90);
  });

  it("gives HLS to the element where hls.js cannot run", async () => {
    const { c, video } = setup(hlsStream(), { hlsViaLibrary: async () => false });
    await c.open(video.v);
    expect(FakeHls.made).toHaveLength(0);
    expect(video.v.getAttribute("src")).toBe(`${BASE}/api/v2/streams/k/0/master.m3u8`);
  });

  it("asks the server to start from the beginning when told to", async () => {
    const { c, calls, video } = setup(stream({ positionMs: 0 }), { positionMs: 0 });
    await c.open(video.v);
    expect(calls.find((x) => x.key === "POST /playback/sessions")?.body).toMatchObject({
      positionMs: 0,
    });
  });

  it("refuses a stream off the server's origin", async () => {
    const { c, video, report } = setup(stream({ streamUrl: "https://evil.example/x" }));
    await c.open(video.v);
    expect(c.phase).toBe("failed");
    expect(c.error).toBe(NO_WAY);
    expect(report).toHaveBeenCalled();
  });

  it("names an episode by its show, code and title", async () => {
    const { c, video } = setup(stream());
    await c.open(video.v);
    await settle();
    expect(c.title).toBe("The Show");
    expect(c.line).toBe("S2 E5 · Pilot");
    expect(c.durationMs).toBe(42 * 60_000);
  });

  it("on an Xbox drops the variants that would change codec mid-stream", async () => {
    const { c, video } = setup(hlsStream(), { xbox: true });
    await c.open(video.v);
    const h = FakeHls.made[0];
    h.levels = [
      { height: 720, bitrate: 3e6, videoCodec: "avc1.64001f", audioCodec: "mp4a.40.2" },
      { height: 1080, bitrate: 8e6, videoCodec: "avc1.640028", audioCodec: "mp4a.40.2" },
      { height: 1080, bitrate: 20e6, videoCodec: "hvc1.2.4.L120.B0", audioCodec: "mp4a.40.2" },
    ];
    h.handlers[FakeHls.Events.MANIFEST_PARSED]("", {});
    expect(h.removeLevel).toHaveBeenCalledWith(2);
    expect(h.levels.map((l) => l.videoCodec)).toEqual(["avc1.64001f", "avc1.640028"]);
    expect(h.startLevel).toBe(1);
  });
});

describe("the audio of a file played whole", () => {
  const FILE = "GET /media-files/0190a000-0000-7000-8000-000000000009";
  // Listed out of order and among other kinds, as a file's tracks are.
  const FILE_TRACKS = [
    { id: "sub", kind: "subtitle", streamIndex: 4, language: "eng" },
    { id: "jpn", kind: "audio", streamIndex: 2, language: "jpn" },
    { id: "vid", kind: "video", streamIndex: 0 },
    { id: "eng", kind: "audio", streamIndex: 1, language: "eng" },
    { id: "com", kind: "audio", streamIndex: 3, language: "eng" },
  ];
  // The browser's list, in the file's audio order: eng, jpn, eng commentary.
  const listed = (...languages: string[]) =>
    languages.map((language, i) => ({ language, enabled: i === 0 }));
  const enabled = (list: { enabled: boolean }[]) => list.map((t) => t.enabled);

  async function playing(
    list: { language: string; enabled: boolean }[] | undefined,
    over: Partial<ControllerOptions> = {},
    start = stream(),
    answers: Record<string, Answer> = { [FILE]: () => json({ tracks: FILE_TRACKS }) },
  ) {
    const s = setup(start, over, answers);
    if (list) Object.defineProperty(s.video.v, "audioTracks", { value: list });
    await s.c.open(s.video.v);
    await settle();
    s.video.fire("loadedmetadata");
    return s;
  }

  it("plays the track picked, by its place among the file's audio, not by its language", async () => {
    const list = listed("eng", "jpn", "eng");
    await playing(list, { audioTrackId: "com" });
    expect(enabled(list)).toEqual([false, false, true]);
  });

  it("plays the first track in the profile's language, ignoring case, when none is picked", async () => {
    const list = listed("eng", "jpn", "eng");
    await playing(list, { audioLanguage: () => "JPN" });
    expect(enabled(list)).toEqual([false, true, false]);
  });

  it("prefers the track picked to the profile's language", async () => {
    const list = listed("eng", "jpn", "eng");
    await playing(list, { audioTrackId: "com", audioLanguage: () => "jpn" });
    expect(enabled(list)).toEqual([false, false, true]);
  });

  it("falls to the picked track's language when the browser lists another number of tracks", async () => {
    const list = listed("jpn", "eng");
    await playing(list, { audioTrackId: "com" });
    expect(enabled(list)).toEqual([false, true]);
  });

  it("leaves the file's default when no track is picked and the profile's language is not in the file", async () => {
    const list = listed("eng", "jpn", "eng");
    await playing(list, { audioLanguage: () => "fra" });
    expect(enabled(list)).toEqual([true, false, false]);
    const none = listed("eng", "jpn", "eng");
    await playing(none);
    expect(enabled(none)).toEqual([true, false, false]);
  });

  it("chooses once the file's tracks arrive when the metadata came first", async () => {
    const list = listed("eng", "jpn", "eng");
    const tracks = held();
    const { c, video } = setup(stream(), { audioTrackId: "jpn" }, { [FILE]: tracks.answer });
    Object.defineProperty(video.v, "audioTracks", { value: list });
    await c.open(video.v);
    video.st.readyState = 1;
    video.fire("loadedmetadata");
    expect(enabled(list)).toEqual([true, false, false]);
    tracks.give(json({ tracks: FILE_TRACKS }));
    await settle();
    expect(enabled(list)).toEqual([false, true, false]);
  });

  it("leaves a browser without audioTracks to the file's default", async () => {
    const { c, report } = await playing(undefined, { audioTrackId: "jpn" });
    expect(c.phase).toBe("playing");
    expect(report).not.toHaveBeenCalled();
  });

  it("leaves an HLS stream's audio to the server", async () => {
    const list = listed("eng", "jpn", "eng");
    await playing(list, { audioTrackId: "jpn" }, hlsStream());
    expect(enabled(list)).toEqual([true, false, false]);
  });
});

describe("subtitles", () => {
  it("reads the session's sidecar through the device and shows it from a blob", async () => {
    const { c, video, fetchText } = setup(
      stream({
        sidecars: [
          {
            trackId: "t1",
            language: "eng",
            format: "webvtt",
            forced: false,
            url: "/api/v2/streams/k/0/subtitles/t1.vtt",
          },
        ],
      }),
    );
    await c.open(video.v);
    expect(fetchText).toHaveBeenCalledWith(`${BASE}/api/v2/streams/k/0/subtitles/t1.vtt`);
    const tracks = video.v.querySelectorAll("track");
    expect(tracks).toHaveLength(1);
    expect(tracks[0].src).toMatch(/^blob:/);
    expect(tracks[0].label).toBe("English");
    expect(tracks[0].kind).toBe("subtitles");
  });

  it("converts an SRT sidecar to WebVTT", async () => {
    const { c, video, fetchText } = setup(
      stream({
        sidecars: [{ trackId: "t1", format: "srt", forced: false, url: "/api/v2/streams/k/0/s" }],
      }),
    );
    fetchText.mockResolvedValue("1\n00:00:01,000 --> 00:00:02,000\nHi");
    const blobs: Blob[] = [];
    URL.createObjectURL = vi.fn((b: Blob) => (blobs.push(b), "blob:x"));
    await c.open(video.v);
    expect(await blobs[0].text()).toBe("WEBVTT\n\n1\n00:00:01.000 --> 00:00:02.000\nHi");
  });

  it("starts on the full track the server picked and lists the file's full tracks", async () => {
    const { c, video } = setup(
      stream({
        sidecars: [
          { trackId: "full", format: "webvtt", forced: false, url: "/api/v2/streams/k/0/f" },
        ],
      }),
      {},
      {
        "GET /media-files/0190a000-0000-7000-8000-000000000009": () =>
          json({
            tracks: [
              { id: "full", kind: "subtitle", forced: false, language: "eng" },
              { id: "frc", kind: "subtitle", forced: true, language: "eng" },
              // A server before 0.55.1 sends only isForced.
              { id: "old", kind: "subtitle", isForced: true, language: "eng" },
              { id: "aud", kind: "audio", forced: false },
            ],
          }),
      },
    );
    await c.open(video.v);
    await settle();
    expect(c.subtitle).toBe("full");
    expect(c.subtitleTracks.map((t) => t.id)).toEqual(["full"]);
    expect(video.v.querySelector("track")?.dataset.shown).toBe("true");
  });

  it("asks the server for a picked track and hides every one for Off", async () => {
    const forced = { trackId: "frc", format: "webvtt", forced: true, url: "/api/v2/streams/k/0/x" };
    const { c, calls, video } = setup(
      stream({ sidecars: [forced] }),
      {},
      {
        [`PUT /playback/sessions/${SESSION}/tracks`]: () =>
          json({
            action: "continue",
            stream: stream({ sidecars: [forced] }),
          }),
      },
    );
    await c.open(video.v);
    expect(c.subtitle).toBe("forced");
    expect(video.v.querySelector("track")?.dataset.shown).toBe("true");
    await c.selectSubtitles("t9");
    expect(calls.filter((x) => x.key.endsWith("/tracks")).at(-1)?.body).toEqual({
      subtitleTrackId: "t9",
    });
    await c.selectSubtitles("off");
    expect(calls.filter((x) => x.key.endsWith("/tracks")).at(-1)?.body).toEqual({});
    expect(video.v.querySelector("track")?.dataset.shown).toBe("false");
  });

  it("puts the subtitles before back and says so when the server refuses a pick", async () => {
    const { c, video, report } = setup(
      stream({ sidecars: [sidecar("full")] }),
      {},
      { [`PUT /playback/sessions/${SESSION}/tracks`]: () => json({ code: "unavailable" }, 503) },
    );
    await c.open(video.v);
    await settle();
    await c.selectSubtitles("t9");
    expect(report).toHaveBeenCalledWith(
      "player.tracks",
      expect.anything(),
      "Couldn’t change subtitles.",
    );
    expect(c.subtitle).toBe("full");
    expect(video.v.querySelector("track")?.dataset.shown).toBe("true");
    expect(c.paused).toBe(false);
  });

  it("closes with the session's notice, not a failed pick, when the session was moved", async () => {
    const { c, video, report } = setup(
      stream(),
      {},
      {
        [POSITION]: () => json({ code: "not_found" }, 404),
        [`GET /playback/sessions/${SESSION}`]: { id: SESSION, movedToDeviceName: "Living Room" },
      },
    );
    await c.open(video.v);
    await c.selectSubtitles("t9");
    expect(c.notice).toBe("Moved to Living Room");
    expect(report).not.toHaveBeenCalledWith("player.tracks", expect.anything(), expect.anything());
  });

  it("starts on an audio track picked, which a subtitle pick keeps", async () => {
    const { c, calls, video } = setup(
      stream(),
      { audioTrackId: "a2" },
      {
        [`PUT /playback/sessions/${SESSION}/tracks`]: () =>
          json({
            action: "continue",
            stream: stream(),
          }),
      },
    );
    await c.open(video.v);
    expect(calls.find((x) => x.key === "POST /playback/sessions")?.body).toMatchObject({
      audioTrackId: "a2",
    });
    await c.selectSubtitles("t9");
    expect(calls.filter((x) => x.key.endsWith("/tracks")).at(-1)?.body).toEqual({
      audioTrackId: "a2",
      subtitleTrackId: "t9",
    });
  });

  const sidecar = (trackId: string) => ({
    trackId,
    format: "webvtt",
    forced: false,
    url: `/api/v2/streams/k/0/${trackId}.vtt`,
  });
  const ids = (v: HTMLVideoElement) => [...v.querySelectorAll("track")].map((t) => t.dataset.id);

  it("reads every sidecar at once, adding each in its place as it loads", async () => {
    const { c, video, fetchText } = setup(
      stream({ sidecars: [sidecar("a"), sidecar("b"), sidecar("c")] }),
    );
    let giveA!: (text: string) => void;
    fetchText
      .mockReturnValueOnce(new Promise((r) => (giveA = r)))
      .mockRejectedValueOnce(new TypeError("down"))
      .mockResolvedValueOnce("WEBVTT");
    await c.open(video.v);
    await settle();
    expect(fetchText).toHaveBeenCalledTimes(3);
    expect(ids(video.v)).toEqual(["c"]);
    giveA("WEBVTT");
    await settle();
    expect(ids(video.v)).toEqual(["a", "c"]);
    await vi.advanceTimersByTimeAsync(SIDECAR_RETRY_MS[0]);
    expect(ids(video.v)).toEqual(["a", "b", "c"]);
  });

  it("plays without waiting for a sidecar, showing it once it loads", async () => {
    const { c, video, fetchText } = setup(stream({ sidecars: [sidecar("full")] }));
    let give!: (text: string) => void;
    fetchText.mockReturnValueOnce(new Promise((r) => (give = r)));
    void c.open(video.v);
    await settle();
    expect(video.v.play).toHaveBeenCalled();
    expect(video.v.querySelectorAll("track")).toHaveLength(0);
    give("WEBVTT");
    await settle();
    expect(video.v.querySelector("track")?.dataset.shown).toBe("true");
  });

  it("plays on at once after a subtitle pick, showing its sidecar once it loads", async () => {
    const { c, video, fetchText } = setup(
      stream(),
      {},
      {
        [`PUT /playback/sessions/${SESSION}/tracks`]: () =>
          json({
            action: "continue",
            stream: stream({ sidecars: [sidecar("t9")] }),
          }),
      },
    );
    await c.open(video.v);
    let give!: (text: string) => void;
    fetchText.mockReturnValueOnce(new Promise((r) => (give = r)));
    void c.selectSubtitles("t9");
    await settle();
    expect(c.paused).toBe(false);
    give("WEBVTT");
    await settle();
    expect(ids(video.v)).toEqual(["t9"]);
    expect(video.v.querySelector("track")?.dataset.shown).toBe("true");
  });

  it("keeps a paused video paused where it was when a subtitle pick restarts the stream", async () => {
    const burned = stream({ positionMs: 100_000, streamUrl: "/api/v2/streams/k/1/file" });
    const { c, calls, video } = setup(
      stream(),
      {},
      {
        [`PUT /playback/sessions/${SESSION}/tracks`]: () =>
          json({ action: "restart", stream: burned }),
      },
    );
    await c.open(video.v);
    video.v.pause();
    await settle();
    const plays = vi.mocked(video.v.play).mock.calls.length;
    await c.selectSubtitles("t9");
    expect(video.v.getAttribute("src")).toBe(`${BASE}${burned.streamUrl}`);
    expect(video.st.paused).toBe(true);
    expect(video.v.play).toHaveBeenCalledTimes(plays);
    expect(c.positionMs).toBe(100_000);
    const at = calls.findIndex((x) => x.key.endsWith("/tracks"));
    expect(calls[at - 1]).toMatchObject({ key: POSITION, body: { paused: true } });
  });

  it("keeps a later pick when the server refuses an earlier one", async () => {
    const answers = [held(), held()];
    let n = 0;
    const { c, video } = setup(
      stream(),
      {},
      { [`PUT /playback/sessions/${SESSION}/tracks`]: () => answers[n++].answer() },
    );
    await c.open(video.v);
    await settle();
    const first = c.selectSubtitles("t9");
    await settle();
    const second = c.selectSubtitles("off");
    await settle();
    answers[0].give(json({ code: "unavailable" }, 503));
    await first;
    expect(c.subtitle).toBe("off");
    answers[1].give(json({ action: "continue", stream: stream() }));
    await second;
    expect(c.subtitle).toBe("off");
  });

  it("plays on after two picks in one round trip whose answers restart the stream", async () => {
    const answers = [held(), held()];
    let n = 0;
    const { c, calls, video } = setup(
      stream(),
      {},
      { [`PUT /playback/sessions/${SESSION}/tracks`]: () => answers[n++].answer() },
    );
    await c.open(video.v);
    await settle();
    const first = c.selectSubtitles("t9");
    await settle();
    const second = c.selectSubtitles("off");
    await settle();
    const last = "/api/v2/streams/k/2/file";
    answers[0].give(
      json({ action: "restart", stream: stream({ streamUrl: "/api/v2/streams/k/1/file" }) }),
    );
    await settle();
    const plays = vi.mocked(video.v.play).mock.calls.length;
    answers[1].give(json({ action: "restart", stream: stream({ streamUrl: last }) }));
    await Promise.all([first, second]);
    expect(video.v.getAttribute("src")).toBe(`${BASE}${last}`);
    expect(vi.mocked(video.v.play).mock.calls.length).toBeGreaterThan(plays);
    expect(video.st.paused).toBe(false);
    for (const x of calls.filter((x) => x.key === POSITION))
      expect(x.body).toMatchObject({ paused: false });
  });

  it("keeps the last pick's stream when an earlier pick's answer comes after it", async () => {
    const answers = [held(), held()];
    let n = 0;
    const { c, video } = setup(
      stream(),
      {},
      { [`PUT /playback/sessions/${SESSION}/tracks`]: () => answers[n++].answer() },
    );
    await c.open(video.v);
    await settle();
    const first = c.selectSubtitles("t9");
    await settle();
    const second = c.selectSubtitles("off");
    await settle();
    const last = "/api/v2/streams/k/2/file";
    answers[1].give(json({ action: "restart", stream: stream({ streamUrl: last }) }));
    await settle();
    answers[0].give(
      json({ action: "restart", stream: stream({ streamUrl: "/api/v2/streams/k/1/file" }) }),
    );
    await Promise.all([first, second]);
    expect(video.v.getAttribute("src")).toBe(`${BASE}${last}`);
    expect(video.st.paused).toBe(false);
  });

  it("keeps the last pick's sidecar when an earlier pick's loads after it", async () => {
    let picks = 0;
    const { c, video, fetchText } = setup(
      stream(),
      {},
      {
        [`PUT /playback/sessions/${SESSION}/tracks`]: () =>
          json({
            action: "continue",
            stream: stream({ sidecars: [sidecar(picks++ === 0 ? "a" : "b")] }),
          }),
      },
    );
    await c.open(video.v);
    let giveA!: (text: string) => void;
    fetchText.mockReturnValueOnce(new Promise((r) => (giveA = r)));
    void c.selectSubtitles("a");
    await settle();
    void c.selectSubtitles("b");
    await settle();
    giveA("WEBVTT");
    await settle();
    expect(ids(video.v)).toEqual(["b"]);
  });

  it("reads a sidecar that fails again after each wait, then plays on without it, reporting it once", async () => {
    const { c, video, fetchText, report } = setup(stream({ sidecars: [sidecar("t1")] }));
    fetchText.mockRejectedValue(new TypeError("down"));
    await c.open(video.v);
    video.st.readyState = 4;
    video.fire("loadeddata");
    await settle();
    expect(fetchText).toHaveBeenCalledTimes(1);
    for (const [i, ms] of SIDECAR_RETRY_MS.entries()) {
      await vi.advanceTimersByTimeAsync(ms - 1);
      expect(fetchText).toHaveBeenCalledTimes(i + 1);
      await vi.advanceTimersByTimeAsync(1);
      expect(fetchText).toHaveBeenCalledTimes(i + 2);
    }
    await vi.advanceTimersByTimeAsync(60 * 60_000);
    expect(fetchText).toHaveBeenCalledTimes(SIDECAR_RETRY_MS.length + 1);
    expect(report.mock.calls.filter(([context]) => context === "player.sidecar")).toHaveLength(1);
    expect(video.v.querySelectorAll("track")).toHaveLength(0);
    expect(video.v.play).toHaveBeenCalled();
  });

  it("reads no sidecar again once closed, leaving no timer", async () => {
    const { c, video, fetchText, report } = setup(stream({ sidecars: [sidecar("t1")] }));
    fetchText.mockRejectedValue(new TypeError("down"));
    await c.open(video.v);
    await settle();
    await c.close();
    expect(vi.getTimerCount()).toBe(0);
    await vi.advanceTimersByTimeAsync(60 * 60_000);
    expect(fetchText).toHaveBeenCalledTimes(1);
    expect(report).not.toHaveBeenCalledWith("player.sidecar", expect.anything());
  });
});

describe("reporting", () => {
  async function playing(start = stream()) {
    const s = setup(start);
    await s.c.open(s.video.v);
    s.video.fire("loadedmetadata");
    s.video.st.readyState = 4;
    s.video.fire("loadeddata");
    s.video.st.currentTime = 90;
    s.video.fire("timeupdate");
    return s;
  }

  it("sends no position report on a timer while playing, as the throughput report carries it", async () => {
    const { calls } = await playing();
    await vi.advanceTimersByTimeAsync(THROUGHPUT_MS * 3);
    expect(keys(calls)).not.toContain(POSITION);
  });

  it("reports playing on after a short pause, which the throughput report would leave paused", async () => {
    const { calls, video } = await playing();
    video.v.pause();
    await settle();
    await vi.advanceTimersByTimeAsync(60_000);
    video.st.currentTime = 95.4;
    await video.v.play();
    await settle();
    expect(calls.filter((c) => c.key === POSITION).map((c) => c.body)).toEqual([
      { positionMs: 90_000, paused: true },
      { positionMs: 95_400, paused: false },
    ]);
  });

  it("reports a pause as paused at once", async () => {
    const { calls, video } = await playing();
    video.st.currentTime = 100;
    video.v.pause();
    await settle();
    expect(calls.at(-1)).toMatchObject({
      key: POSITION,
      body: { positionMs: 100_000, paused: true },
    });
  });

  it("reports where a seek landed", async () => {
    const { c, calls, video } = await playing();
    c.seek(300_000);
    video.fire("seeked");
    await settle();
    expect(video.st.currentTime).toBe(300);
    expect(calls.at(-1)).toMatchObject({ key: POSITION, body: { positionMs: 300_000 } });
  });

  it("reports the resume point, not the element's 0, before the stream has moved there", async () => {
    const { c, calls, video } = setup(stream());
    await c.open(video.v);
    video.v.pause();
    await settle();
    expect(calls.at(-1)).toMatchObject({
      key: POSITION,
      body: { positionMs: 90_000, paused: true },
    });
  });

  it("checks the session before playing on after a long pause", async () => {
    const { calls, video } = await playing();
    video.v.pause();
    await settle();
    await vi.advanceTimersByTimeAsync(LONG_PAUSE_MS);
    const before = calls.length;
    await video.v.play();
    await settle();
    expect(keys(calls.slice(before))).toEqual([POSITION]);
    expect(video.st.paused).toBe(false);
  });

  it("moves without playing on a seek that stays paused, checking the session at the next play", async () => {
    const { c, calls, video } = await playing();
    video.v.pause();
    await settle();
    vi.setSystemTime(Date.now() + LONG_PAUSE_MS);
    c.seek(300_000, true);
    video.fire("seeked");
    await settle();
    expect(video.st.currentTime).toBe(300);
    expect(video.st.paused).toBe(true);
    expect(calls.at(-1)).toMatchObject({
      key: POSITION,
      body: { positionMs: 300_000, paused: true },
    });
    const before = calls.length;
    await video.v.play();
    await settle();
    expect(keys(calls.slice(before))).toEqual([POSITION]);
    expect(video.st.paused).toBe(false);
  });
});

describe("the position", () => {
  it("moves on for position listeners alone as the video plays", async () => {
    const { c, video } = setup(stream());
    await c.open(video.v);
    const state = vi.fn();
    const position = vi.fn();
    c.subscribe(state);
    const off = c.onPosition(position);
    video.st.currentTime = 95;
    video.fire("timeupdate");
    expect(position).toHaveBeenCalledOnce();
    expect(state).not.toHaveBeenCalled();
    off();
    video.fire("timeupdate");
    expect(position).toHaveBeenCalledOnce();
  });

  it("tells no position listener while the page is hidden, and one as it comes back", async () => {
    const { c, video } = setup(stream());
    await c.open(video.v);
    const position = vi.fn();
    c.onPosition(position);
    const seen = vi.spyOn(document, "visibilityState", "get").mockReturnValue("hidden");
    document.dispatchEvent(new Event("visibilitychange"));
    video.st.currentTime = 95;
    video.fire("timeupdate");
    expect(position).not.toHaveBeenCalled();
    seen.mockReturnValue("visible");
    document.dispatchEvent(new Event("visibilitychange"));
    expect(position).toHaveBeenCalledOnce();
    seen.mockRestore();
    await c.close();
  });
});

describe("going out of sight", () => {
  it("reports the position as the app is hidden, and stops once closed", async () => {
    const { c, calls, video } = setup(stream());
    await c.open(video.v);
    video.st.currentTime = 70;
    video.fire("timeupdate");
    const hidden = vi.spyOn(document, "visibilityState", "get").mockReturnValue("hidden");
    document.dispatchEvent(new Event("visibilitychange"));
    await settle();
    expect(calls.at(-1)).toMatchObject({ key: POSITION, body: { positionMs: 70_000 } });
    expect(video.st.paused).toBe(false);
    await c.close();
    const before = calls.length;
    document.dispatchEvent(new Event("visibilitychange"));
    await settle();
    expect(calls.length).toBe(before);
    hidden.mockRestore();
  });

  it("pauses on an Xbox, which may not play in the background, reporting the position paused", async () => {
    const { c, calls, video } = setup(stream(), { xbox: true });
    await c.open(video.v);
    video.st.currentTime = 70;
    video.fire("timeupdate");
    expect(video.st.paused).toBe(false);
    const hidden = vi.spyOn(document, "visibilityState", "get").mockReturnValue("hidden");
    document.dispatchEvent(new Event("visibilitychange"));
    await settle();
    expect(video.st.paused).toBe(true);
    expect(calls.at(-1)).toMatchObject({
      key: POSITION,
      body: { positionMs: 70_000, paused: true },
    });
    hidden.mockRestore();
    await c.close();
  });

  describe("on an Xbox, where nothing plays out of sight", () => {
    let hidden: ReturnType<typeof vi.spyOn>;
    beforeEach(() => {
      hidden = vi.spyOn(document, "visibilityState", "get").mockReturnValue("visible");
    });
    afterEach(() => hidden.mockRestore());
    const hide = () => {
      hidden.mockReturnValue("hidden");
      document.dispatchEvent(new Event("visibilitychange"));
    };

    it("leaves a stream paused that a start answers once the app is hidden, reporting it paused", async () => {
      const later = held();
      const { c, calls, video } = setup(
        stream(),
        { xbox: true },
        {
          "POST /playback/sessions": later.answer,
        },
      );
      const opening = c.open(video.v);
      await settle();
      hide();
      later.give(json(stream(), 201));
      await opening;
      await settle();
      expect(c.phase).toBe("playing");
      expect(video.v.play).not.toHaveBeenCalled();
      expect(calls.filter((x) => x.key === POSITION).at(-1)?.body).toMatchObject({ paused: true });
      hidden.mockReturnValue("visible");
      document.dispatchEvent(new Event("visibilitychange"));
      void video.v.play();
      await settle();
      expect(calls.filter((x) => x.key === POSITION).at(-1)?.body).toMatchObject({ paused: false });
    });

    it("plays a stream a start answers on the desktop, hidden or not", async () => {
      const later = held();
      const { c, video } = setup(
        stream(),
        { xbox: false },
        {
          "POST /playback/sessions": later.answer,
        },
      );
      const opening = c.open(video.v);
      await settle();
      hide();
      later.give(json(stream(), 201));
      await opening;
      expect(video.v.play).toHaveBeenCalledOnce();
    });

    it("plays on once the start is answered with the app in sight", async () => {
      const { c, video } = setup(stream(), { xbox: true });
      await c.open(video.v);
      expect(video.v.play).toHaveBeenCalledOnce();
    });

    it("leaves a video paused that a subtitle pick's answer would play on", async () => {
      const later = held();
      const { c, video } = setup(
        stream(),
        { xbox: true },
        {
          [`PUT /playback/sessions/${SESSION}/tracks`]: later.answer,
        },
      );
      await c.open(video.v);
      const picking = c.selectSubtitles("t9");
      await settle();
      hide();
      later.give(json({ action: "continue", stream: stream() }));
      await picking;
      expect(video.st.paused).toBe(true);
    });

    it("leaves a video paused that a long pause's check would play on", async () => {
      const later = held();
      let reports = 0;
      const { c, video } = setup(
        stream(),
        { xbox: true },
        {
          [POSITION]: () => (reports++ < 1 ? new Response(null, { status: 204 }) : later.answer()),
        },
      );
      await c.open(video.v);
      video.st.readyState = 4;
      video.fire("loadeddata");
      video.v.pause();
      await settle();
      await vi.advanceTimersByTimeAsync(LONG_PAUSE_MS);
      void video.v.play();
      await settle();
      hide();
      later.give(new Response(null, { status: 204 }));
      await settle();
      expect(c.phase).toBe("playing");
      expect(video.st.paused).toBe(true);
    });
  });
});

describe("closing", () => {
  it("ends the session at the position reached and reports nothing after", async () => {
    const { c, calls, video } = setup(stream());
    await c.open(video.v);
    video.st.currentTime = 123.4;
    video.fire("timeupdate");
    await c.close();
    expect(calls.at(-1)).toMatchObject({ key: END, params: { positionMs: "123400" } });
    expect(video.v.getAttribute("src")).toBeNull();
    const before = calls.length;
    await vi.advanceTimersByTimeAsync(THROUGHPUT_MS * 3);
    expect(calls.length).toBe(before);
    expect(c.phase).toBe("closed");
  });

  it("lets go of a direct-played file's resource, with its source already removed", async () => {
    const { c, video } = setup(stream());
    const srcAtLoad: (string | null)[] = [];
    vi.spyOn(video.v, "load").mockImplementation(
      () => void srcAtLoad.push(video.v.getAttribute("src")),
    );
    await c.open(video.v);
    srcAtLoad.length = 0;
    await c.close();
    expect(srcAtLoad).toEqual([null]);
  });

  it("leaves the release of an hls.js stream to hls.js", async () => {
    const { c, video } = setup(hlsStream());
    const load = vi.spyOn(video.v, "load").mockImplementation(() => {});
    await c.open(video.v);
    load.mockClear();
    await c.close();
    expect(FakeHls.made[0].destroy).toHaveBeenCalled();
    expect(load).not.toHaveBeenCalled();
  });

  it("ends a video played to its end at its length, which marks it watched", async () => {
    const { c, calls, video } = setup(stream());
    await c.open(video.v);
    video.st.duration = 2520;
    video.st.currentTime = 2519.9;
    video.st.ended = true;
    video.fire("ended");
    expect(c.ended).toBe(true);
    await c.close();
    expect(calls.at(-1)).toMatchObject({ key: END, params: { positionMs: "2520000" } });
  });

  it("names the title played, with its show, once the server has where its session ended", async () => {
    const SHOW = "0190a000-0000-7000-8000-00000000000b";
    const ended: boolean[] = [];
    const played = vi.fn(() => void ended.push(keys(calls).includes(END)));
    const { c, calls, video } = setup(
      stream(),
      { played },
      {
        [`GET /items/${ITEM}`]: () =>
          json({ id: ITEM, kind: "episode", parsedTitle: "x", showId: SHOW }),
      },
    );
    await c.open(video.v);
    await settle();
    expect(played).not.toHaveBeenCalled();
    await c.close();
    expect(played.mock.calls).toEqual([[{ id: ITEM, showId: SHOW }]]);
    expect(ended).toEqual([true]);
  });

  it("has every close wait for the end of the session the first began", async () => {
    const later = held();
    const { c, calls, video } = setup(stream(), {}, { [END]: later.answer });
    await c.open(video.v);
    let done = 0;
    void c.close().then(() => done++);
    void c.close().then(() => done++);
    await settle();
    expect(keys(calls).filter((k) => k === END)).toHaveLength(1);
    expect(done).toBe(0);
    later.give(new Response(null, { status: 204 }));
    await settle();
    expect(done).toBe(2);
  });

  it("ends a session the server answers after the viewer has left, before close resolves, without playing it", async () => {
    let answer!: () => void;
    const { c, calls, video } = setup(stream(), {
      snapshot: () => new Promise((r) => (answer = () => r(snap))),
    });
    const opening = c.open(video.v);
    const closing = c.close();
    answer();
    await closing;
    expect(keys(calls).filter((k) => k !== `GET /items/${ITEM}`)).toEqual([
      "POST /playback/sessions",
      END,
    ]);
    await opening;
    expect(video.v.play).not.toHaveBeenCalled();
  });
});

describe("an answer after closing", () => {
  const EVENTS = `POST /playback/sessions/${SESSION}/events`;
  const restart = () => json({ action: "restart", stream: hlsStream() });
  const fails = (video: ReturnType<typeof fakeVideo>) => {
    Object.defineProperty(video.v, "error", { value: { code: 4, message: "unsupported" } });
    video.fire("error");
  };
  const quiet = (c: PlayerController, video: ReturnType<typeof fakeVideo>) => {
    expect(c.phase).toBe("closed");
    expect(FakeHls.made).toHaveLength(0);
    expect(video.v.getAttribute("src")).toBeNull();
  };

  it("plays nothing a subtitle pick's answer brings", async () => {
    const later = held();
    const { c, video } = setup(
      stream(),
      {},
      { [`PUT /playback/sessions/${SESSION}/tracks`]: later.answer },
    );
    await c.open(video.v);
    const picking = c.selectSubtitles("t9");
    await settle();
    await c.close();
    const plays = vi.mocked(video.v.play).mock.calls.length;
    later.give(restart());
    await picking;
    quiet(c, video);
    expect(video.v.play).toHaveBeenCalledTimes(plays);
  });

  it("plays nothing a failure report's answer brings", async () => {
    const later = held();
    const { c, video } = setup(stream(), {}, { [EVENTS]: later.answer });
    await c.open(video.v);
    fails(video);
    await settle();
    await c.close();
    later.give(restart());
    await settle();
    quiet(c, video);
  });

  it("plays nothing the long-pause check brings", async () => {
    const later = held();
    let reports = 0;
    const { c, calls, video } = setup(
      stream(),
      {},
      { [POSITION]: () => (reports++ < 1 ? new Response(null, { status: 204 }) : later.answer()) },
    );
    await c.open(video.v);
    video.st.readyState = 4;
    video.fire("loadeddata");
    video.v.pause();
    await settle();
    await vi.advanceTimersByTimeAsync(LONG_PAUSE_MS);
    void video.v.play();
    await settle();
    await c.close();
    later.give(json({ code: "not_found" }, 404));
    await settle();
    quiet(c, video);
    expect(keys(calls).filter((k) => k === "POST /playback/sessions")).toHaveLength(1);
  });

  it("starts no session when the server ended the old one before the failure report", async () => {
    const later = held();
    const { c, calls, video } = setup(stream(), {}, { [EVENTS]: later.answer });
    await c.open(video.v);
    fails(video);
    await settle();
    await c.close();
    later.give(json({ code: "not_found" }, 404));
    await settle();
    quiet(c, video);
    expect(keys(calls).filter((k) => k === "POST /playback/sessions")).toHaveLength(1);
  });

  it("ends a session the server started again as the viewer left, before close resolves", async () => {
    const OTHER = "0190a000-0000-7000-8000-000000000008";
    const later = held();
    let starts = 0;
    const { c, calls, video } = setup(
      stream(),
      {},
      {
        "POST /playback/sessions": () => (starts++ === 0 ? json(stream(), 201) : later.answer()),
        [EVENTS]: () => json({ code: "not_found" }, 404),
        [`DELETE /playback/sessions/${OTHER}`]: null,
      },
    );
    await c.open(video.v);
    fails(video);
    await vi.waitFor(() => expect(starts).toBe(2));
    let closed = false;
    const closing = c.close().then(() => (closed = true));
    await settle();
    expect(closed).toBe(false);
    later.give(json(hlsStream({ sessionId: OTHER }), 201));
    await closing;
    quiet(c, video);
    expect(calls.filter((x) => x.key.startsWith("DELETE"))).toMatchObject([
      { key: `DELETE /playback/sessions/${OTHER}`, params: { positionMs: "90000" } },
    ]);
  });
});

describe("failure", () => {
  it("moves to the server's next entry when the element fails", async () => {
    const { c, calls, video } = setup(
      stream(),
      {},
      {
        [`POST /playback/sessions/${SESSION}/events`]: () =>
          json({
            action: "restart",
            stream: hlsStream({ positionMs: 90_000 }),
          }),
      },
    );
    await c.open(video.v);
    Object.defineProperty(video.v, "error", { value: { code: 4, message: "unsupported" } });
    video.fire("error");
    await settle();
    expect(calls.find((x) => x.key.endsWith("/events"))?.body).toMatchObject({
      kind: "client_failure",
      reason: "unsupported",
    });
    expect(FakeHls.made).toHaveLength(1);
    expect(c.stream?.streamKind).toBe("hls");
  });

  it("counts a load with no frame within the start window as a failure", async () => {
    const { c, calls, video } = setup(
      stream(),
      {},
      {
        [`POST /playback/sessions/${SESSION}/events`]: () => json({ code: "conflict" }, 409),
      },
    );
    await c.open(video.v);
    await vi.advanceTimersByTimeAsync(29_999);
    expect(calls.some((x) => x.key.endsWith("/events"))).toBe(false);
    await vi.advanceTimersByTimeAsync(1);
    expect(calls.find((x) => x.key.endsWith("/events"))?.body).toMatchObject({
      kind: "client_failure",
      reason: "Playback did not start within 30 s",
    });
    expect(c.phase).toBe("failed");
  });

  it("stops and says where another device took the session with Move here", async () => {
    const { c, calls, video } = setup(
      stream(),
      {},
      {
        [`POST /playback/sessions/${SESSION}/events`]: () => json({ code: "not_found" }, 404),
        [`GET /playback/sessions/${SESSION}`]: { id: SESSION, movedToDeviceName: "Living Room" },
      },
    );
    await c.open(video.v);
    Object.defineProperty(video.v, "error", { value: { code: 2, message: "network" } });
    video.fire("error");
    await settle();
    expect(c.phase).toBe("failed");
    expect(c.error).toBe("Moved to Living Room");
    expect(keys(calls).filter((k) => k === "POST /playback/sessions")).toHaveLength(1);
  });

  it("names where it went when another device takes the session in play, and plays on until closed", async () => {
    let moved: (sessionId: string) => void = () => {};
    const off = vi.fn();
    const { c, video } = setup(
      stream(),
      { onMoved: (m) => ((moved = m), off) },
      {
        [`GET /playback/sessions/${SESSION}`]: { id: SESSION, movedToDeviceName: "Living Room" },
      },
    );
    await c.open(video.v);
    await video.v.play();
    moved("0190a000-0000-7000-8000-0000000000ff");
    await settle();
    expect(c.phase).toBe("playing");
    expect(c.notice).toBeUndefined();
    moved(SESSION);
    await settle();
    expect(c.notice).toBe("Moved to Living Room");
    expect(c.phase).toBe("playing");
    expect(c.error).toBeUndefined();
    await c.close();
    expect(off).toHaveBeenCalledOnce();
  });

  it("says the server's admin stopped the session in play, and nothing for another end", async () => {
    let ended: (sessionId: string) => void = () => {};
    const off = vi.fn();
    let session: object = { id: SESSION };
    const { c, calls, video } = setup(
      stream(),
      { onEnded: (e) => ((ended = e), off) },
      { [`GET /playback/sessions/${SESSION}`]: () => json(session) },
    );
    await c.open(video.v);
    await video.v.play();
    ended("0190a000-0000-7000-8000-0000000000ff");
    await settle();
    expect(keys(calls)).not.toContain(`GET /playback/sessions/${SESSION}`);
    ended(SESSION);
    await settle();
    expect(keys(calls)).toContain(`GET /playback/sessions/${SESSION}`);
    expect(c.notice).toBeUndefined();
    expect(c.phase).toBe("playing");
    session = { id: SESSION, endReason: "admin", endMessage: "Maintenance" };
    ended(SESSION);
    await settle();
    expect(c.notice).toBe("Stopped by the server’s admin: Maintenance");
    await c.close();
    expect(off).toHaveBeenCalledOnce();
  });

  it("reads its session once when an end may have gone unheard, and closes with its notice", async () => {
    let ended: (sessionId?: string) => void = () => {};
    let session: object = { id: SESSION };
    const { c, calls, video } = setup(
      stream(),
      { onEnded: (e) => ((ended = e), () => {}) },
      { [`GET /playback/sessions/${SESSION}`]: () => json(session) },
    );
    const reads = () => keys(calls).filter((k) => k === `GET /playback/sessions/${SESSION}`);
    await c.open(video.v);
    await video.v.play();
    ended();
    await settle();
    expect(reads()).toHaveLength(1);
    expect(c.notice).toBeUndefined();
    expect(c.phase).toBe("playing");
    session = { id: SESSION, movedToDeviceName: "Living Room" };
    ended();
    await settle();
    expect(reads()).toHaveLength(2);
    expect(c.notice).toBe("Moved to Living Room");
  });

  it("reads no session when an end may have gone unheard before one has started", async () => {
    let ended: (sessionId?: string) => void = () => {};
    const start = held();
    const { c, calls, video } = setup(
      stream(),
      { onEnded: (e) => ((ended = e), () => {}) },
      { "POST /playback/sessions": start.answer },
    );
    void c.open(video.v);
    await settle();
    ended();
    await settle();
    expect(keys(calls).filter((k) => k.startsWith("GET /playback/sessions/"))).toEqual([]);
    expect(c.notice).toBeUndefined();
  });

  it("reads no session for an end it made itself", async () => {
    let ended: (sessionId: string) => void = () => {};
    const { c, calls, video } = setup(
      stream(),
      { onEnded: (e) => ((ended = e), () => {}) },
      { [`GET /playback/sessions/${SESSION}`]: { id: SESSION, endReason: "admin" } },
    );
    await c.open(video.v);
    await video.v.play();
    const closing = c.close();
    ended(SESSION);
    await closing;
    await settle();
    expect(keys(calls)).not.toContain(`GET /playback/sessions/${SESSION}`);
    expect(c.notice).toBeUndefined();
  });

  it("starts no new session for one the server's admin stopped once its stream fails", async () => {
    const { c, calls, video } = setup(
      stream(),
      {},
      {
        [`POST /playback/sessions/${SESSION}/events`]: () => json({ code: "not_found" }, 404),
        [`GET /playback/sessions/${SESSION}`]: { id: SESSION, endReason: "admin" },
      },
    );
    await c.open(video.v);
    Object.defineProperty(video.v, "error", { value: { code: 2, message: "network" } });
    video.fire("error");
    await settle();
    expect(c.phase).toBe("failed");
    expect(c.error).toBe("Stopped by the server’s admin.");
    expect(keys(calls).filter((k) => k === "POST /playback/sessions")).toHaveLength(1);
  });

  it("says so when no entry is left", async () => {
    const { c, video } = setup(
      stream(),
      {},
      {
        [`POST /playback/sessions/${SESSION}/events`]: () => json({ code: "conflict" }, 409),
      },
    );
    await c.open(video.v);
    Object.defineProperty(video.v, "error", { value: { code: 3, message: "decode" } });
    video.fire("error");
    await settle();
    expect(c.phase).toBe("failed");
    expect(c.error).toBe(NO_WAY);
  });

  it("keeps a paused stream paused through the next entry", async () => {
    const { c, video } = setup(
      stream(),
      {},
      {
        [`POST /playback/sessions/${SESSION}/events`]: () =>
          json({ action: "restart", stream: hlsStream({ positionMs: 90_000 }) }),
      },
    );
    await c.open(video.v);
    video.v.pause();
    Object.defineProperty(video.v, "error", { value: { code: 2, message: "network" } });
    video.fire("error");
    await settle();
    expect(c.stream?.streamKind).toBe("hls");
    expect(video.v.play).toHaveBeenCalledOnce();
    expect(video.st.paused).toBe(true);
  });

  it("says there is no way to play a title the server refuses to start", async () => {
    const { c, video } = setup(
      stream(),
      {},
      {
        "POST /playback/sessions": () =>
          json({ code: "conflict", message: "the title is unavailable" }, 409),
      },
    );
    await c.open(video.v);
    expect(c.phase).toBe("failed");
    expect(c.error).toBe(NO_WAY);
  });
});

describe("up next", () => {
  const NEXT = "0190a000-0000-7000-8000-00000000000a";
  const PROFILE = "0190a000-0000-7000-8000-000000000002";
  const UP_NEXT = `GET /profiles/${PROFILE}/up-next/${ITEM}`;
  const next =
    (over = {}) =>
    () =>
      json({ itemId: NEXT, kind: "episode", title: "The Show · S2 E6 · Next", ...over });

  async function ends(over: Partial<ControllerOptions>, answers: Record<string, Answer>) {
    const s = setup(stream(), over, {
      [`GET /items/${NEXT}`]: () => json({ id: NEXT, kind: "movie", parsedTitle: "Next one" }),
      ...answers,
    });
    await s.c.open(s.video.v);
    s.video.st.duration = 2520;
    s.video.st.ended = true;
    s.video.fire("ended");
    await settle();
    return s;
  }

  it("ends the session at its length, then offers what the server plays next", async () => {
    const { c, calls } = await ends({ askNext: true }, { [UP_NEXT]: next() });
    const end = calls.findIndex((x) => x.key === END);
    expect(calls[end].params).toEqual({ positionMs: "2520000" });
    expect(calls.findLastIndex((x) => x.key === UP_NEXT)).toBeGreaterThan(end);
    expect(c.phase).toBe("up-next");
    expect(c.upNext).toEqual({ title: "The Show · S2 E6 · Next" });
    expect(c.ended).toBe(false);
  });

  it("plays the next row of the playlist in it, from the start", async () => {
    const { c, calls, video } = await ends(
      { askNext: true, playlistId: "p", index: 3 },
      { [UP_NEXT]: next({ index: 4, editionId: "e5" }) },
    );
    expect(calls.find((x) => x.key === UP_NEXT)?.params).toEqual({ playlistId: "p", index: "3" });
    await c.playNext();
    await settle();
    expect(calls.filter((x) => x.key === "POST /playback/sessions").at(-1)?.body).toMatchObject({
      itemId: NEXT,
      editionId: "e5",
      playlistId: "p",
      index: 4,
      positionMs: 0,
    });
    expect(c.phase).toBe("playing");
    expect(c.upNext).toBeUndefined();
    expect(c.title).toBe("Next one");
    expect(video.v.play).toHaveBeenCalled();
  });

  it("names each title played: the one that ended, then the next once closed", async () => {
    const played = vi.fn();
    const { c } = await ends({ askNext: true, played }, { [UP_NEXT]: next() });
    expect(played.mock.calls).toEqual([[{ id: ITEM }]]);
    await c.playNext();
    await settle();
    await c.close();
    expect(played.mock.calls).toEqual([[{ id: ITEM }], [{ id: NEXT }]]);
  });

  it("names the title that ended once when closed from Up next or its end", async () => {
    for (const answer of [next(), null]) {
      const played = vi.fn();
      const { c } = await ends({ askNext: true, played }, { [UP_NEXT]: answer });
      await c.close();
      expect(played.mock.calls).toEqual([[{ id: ITEM }]]);
    }
  });

  it("plays the next movie of the collection in it", async () => {
    const { c, calls } = await ends(
      { askNext: true, collectionId: "c" },
      { [UP_NEXT]: next({ collectionId: "c" }) },
    );
    expect(calls.find((x) => x.key === UP_NEXT)?.params).toEqual({ collectionId: "c" });
    await c.playNext();
    expect(calls.filter((x) => x.key === "POST /playback/sessions").at(-1)?.body).toMatchObject({
      itemId: NEXT,
      collectionId: "c",
    });
  });

  it("names the next row's place in the playlist", async () => {
    const { c } = await ends(
      { askNext: true, playlistId: "p", index: 3 },
      {
        [UP_NEXT]: next({ index: 4 }),
        [`GET /profiles/${PROFILE}/playlists/p`]: () =>
          json({
            id: "p",
            name: "MCU Chronological",
            itemCount: 27,
          }),
      },
    );
    expect(c.upNext).toEqual({
      title: "The Show · S2 E6 · Next",
      line: "5 of 27 in MCU Chronological",
    });
  });

  it("names the next movie's place in the collection", async () => {
    const { c } = await ends(
      { askNext: true, collectionId: "c" },
      {
        [UP_NEXT]: next({ collectionId: "c" }),
        "GET /collections/c": () => json({ id: "c", name: "The Dollars Trilogy" }),
        "GET /collections/c/movies": () =>
          json({
            items: [{ id: ITEM }, { id: NEXT }, { id: "0190a000-0000-7000-8000-00000000000b" }],
          }),
      },
    );
    expect(c.upNext?.line).toBe("2 of 3 in The Dollars Trilogy");
  });

  it("offers the next without a place it cannot read, reporting it", async () => {
    const { c, report } = await ends(
      { askNext: true, playlistId: "p", index: 3 },
      { [UP_NEXT]: next({ index: 4 }) },
    );
    expect(c.phase).toBe("up-next");
    expect(c.upNext).toEqual({ title: "The Show · S2 E6 · Next" });
    expect(report).toHaveBeenCalledWith("player.place", expect.anything());
  });

  it("has a close while the session ends at the video's end wait for that end", async () => {
    const later = held();
    const { c, calls } = await ends({ askNext: true }, { [END]: later.answer });
    let closed = false;
    void c.close().then(() => (closed = true));
    await settle();
    expect(closed).toBe(false);
    later.give(new Response(null, { status: 204 }));
    await settle();
    expect(closed).toBe(true);
    expect(calls.filter((x) => x.key === END)).toMatchObject([
      { params: { positionMs: "2520000" } },
    ]);
  });

  it("offers nothing once closed while the server was asked", async () => {
    const later = held();
    const { c } = await ends({ askNext: true }, { [UP_NEXT]: later.answer });
    await c.close();
    later.give(next()());
    await settle();
    expect(c.phase).toBe("closed");
    expect(c.upNext).toBeUndefined();
  });

  describe("on Next before the end", () => {
    async function playing(over: Partial<ControllerOptions>, answers: Record<string, Answer>) {
      const s = setup(stream(), over, {
        [`GET /items/${NEXT}`]: () => json({ id: NEXT, kind: "movie", parsedTitle: "Next one" }),
        [`DELETE /playback/sessions/${SESSION}`]: null,
        ...answers,
      });
      await s.c.open(s.video.v);
      await settle();
      s.video.st.currentTime = 123.4;
      s.video.fire("timeupdate");
      return s;
    }

    it("ends the session where it is and plays the next row from its start", async () => {
      const played = vi.fn();
      const { c, calls, video } = await playing(
        { askNext: true, played, playlistId: "p", index: 3 },
        { [UP_NEXT]: next({ index: 4 }) },
      );
      expect(calls.find((x) => x.key === UP_NEXT)?.params).toEqual({ playlistId: "p", index: "3" });
      expect(c.hasNext).toBe(true);
      await c.skipToNext();
      await settle();
      const end = calls.findIndex((x) => x.key === END);
      expect(calls[end].params).toEqual({ positionMs: "123400" });
      const start = calls.findLastIndex((x) => x.key === "POST /playback/sessions");
      expect(start).toBeGreaterThan(end);
      expect(calls[start].body).toMatchObject({
        itemId: NEXT,
        playlistId: "p",
        index: 4,
        positionMs: 0,
      });
      expect(played.mock.calls).toEqual([[{ id: ITEM }]]);
      expect(c.phase).toBe("playing");
      expect(c.title).toBe("Next one");
      expect(video.v.play).toHaveBeenCalled();
    });

    it("offers no Next when nothing follows, or unless asked", async () => {
      const none = await playing(
        { askNext: true },
        { [UP_NEXT]: () => new Response(null, { status: 204 }) },
      );
      expect(none.c.hasNext).toBe(false);
      const alone = await playing({}, { [UP_NEXT]: next() });
      expect(alone.c.hasNext).toBe(false);
      expect(keys(alone.calls)).not.toContain(UP_NEXT);
    });

    it("starts nothing once closed while the session was ending, and the close waits for that end", async () => {
      const later = held();
      const { c, calls } = await playing(
        { askNext: true },
        { [UP_NEXT]: next(), [END]: later.answer },
      );
      const skipping = c.skipToNext();
      await settle();
      let closed = false;
      void c.close().then(() => (closed = true));
      await settle();
      expect(closed).toBe(false);
      later.give(new Response(null, { status: 204 }));
      await skipping;
      await settle();
      expect(closed).toBe(true);
      expect(c.phase).toBe("closed");
      expect(keys(calls).filter((k) => k === "POST /playback/sessions")).toHaveLength(1);
    });
  });

  it("ends when nothing follows", async () => {
    const { c } = await ends(
      { askNext: true },
      { [UP_NEXT]: () => new Response(null, { status: 204 }) },
    );
    expect(c.ended).toBe(true);
    expect(c.upNext).toBeUndefined();
  });

  it("asks nothing unless told to", async () => {
    const { c, calls } = await ends({}, { [UP_NEXT]: next() });
    expect(c.ended).toBe(true);
    expect(keys(calls)).not.toContain(UP_NEXT);
  });
});

describe("skipping intros and credits", () => {
  const FILE = "GET /media-files/0190a000-0000-7000-8000-000000000009";
  const INTRO = { id: "i", kind: "intro", startMs: 60_000, endMs: 150_000, source: "audio" };
  const CREDITS = {
    id: "c",
    kind: "credits",
    startMs: 2_400_000,
    endMs: 2_517_000,
    source: "chapter",
  };
  const MIDDLE = {
    id: "m",
    kind: "credits",
    startMs: 2_000_000,
    endMs: 2_100_000,
    source: "chapter",
  };
  type Modes = { introSkip?: "button" | "auto" | "off"; creditsSkip?: "button" | "auto" | "off" };

  /** Playing from 0 a 2520 s file with the segments given, under the profile's modes. */
  async function playing(
    segments: unknown[] | undefined,
    modes: Modes = {},
    over: Partial<ControllerOptions> = {},
    answers: Record<string, Answer> = {},
  ) {
    const s = setup(
      stream({ positionMs: 0 }),
      { skipModes: () => modes, ...over },
      {
        [FILE]: () => json({ tracks: [], durationMs: 2_520_000, ...(segments && { segments }) }),
        ...answers,
      },
    );
    await s.c.open(s.video.v);
    await settle();
    s.video.st.duration = 2520;
    s.video.st.paused = false;
    /** The playhead plays on to ms. */
    const at = (ms: number) => {
      s.video.st.currentTime = ms / 1000;
      s.video.fire("timeupdate");
    };
    return { ...s, at };
  }

  it("shows Skip Intro while the playhead is in the intro, by default, and skips to its end", async () => {
    const { c, video, at } = await playing([INTRO]);
    at(59_999);
    expect(c.segment).toBeUndefined();
    at(60_000);
    expect(c.segment?.kind).toBe("intro");
    expect(video.st.currentTime).toBe(60);
    c.skipSegment();
    expect(video.st.currentTime).toBe(150);
    at(150_000);
    expect(c.segment).toBeUndefined();
  });

  it("leaves a paused video paused as it skips", async () => {
    const { c, video, at } = await playing([INTRO]);
    at(70_000);
    video.v.pause();
    c.skipSegment();
    expect(video.st.currentTime).toBe(150);
    expect(video.st.paused).toBe(true);
  });

  it("skips by itself once in auto, and a seek back into it shows the button instead", async () => {
    const { c, video, at } = await playing([INTRO], { introSkip: "auto" });
    at(61_000);
    expect(video.st.currentTime).toBe(150);
    expect(c.segment).toBeUndefined();
    c.seek(70_000);
    at(70_000);
    expect(video.st.currentTime).toBe(70);
    expect(c.segment?.kind).toBe("intro");
  });

  it("skips a segment play starts in, in auto, once the element has moved there", async () => {
    const s = setup(
      stream({ positionMs: 90_000 }),
      { skipModes: () => ({ introSkip: "auto" }) },
      {
        [FILE]: () => json({ tracks: [], segments: [INTRO] }),
      },
    );
    await s.c.open(s.video.v);
    await settle();
    // The element reads 0 until it has moved to the start: no segment is judged from that 0.
    s.video.st.currentTime = 0;
    s.video.fire("timeupdate");
    expect(s.video.st.currentTime).toBe(0);
    s.video.fire("loadedmetadata");
    s.video.fire("timeupdate");
    expect(s.video.st.currentTime).toBe(150);
  });

  it("a viewer's seek into an auto segment not yet reached leaves it to the button", async () => {
    const { c, video, at } = await playing([INTRO], { introSkip: "auto" });
    c.seek(100_000);
    at(100_000);
    expect(video.st.currentTime).toBe(100);
    expect(c.segment?.kind).toBe("intro");
  });

  it("does nothing in a segment whose mode is off", async () => {
    const { c, video, at } = await playing([INTRO, CREDITS], {
      introSkip: "off",
      creditsSkip: "auto",
    });
    at(70_000);
    expect(c.segment).toBeUndefined();
    expect(video.st.currentTime).toBe(70);
  });

  it("shows nothing for a file without segments, as while the server's setting is off", async () => {
    const { c, at } = await playing(undefined, { introSkip: "auto" });
    at(70_000);
    expect(c.segment).toBeUndefined();
  });

  it("skips credits that end within 5 s of the end to the end, where Up next follows", async () => {
    const { c, video, at } = await playing([CREDITS]);
    at(2_450_000);
    expect(c.segment).toMatchObject({ kind: "credits" });
    c.skipSegment();
    expect(video.st.currentTime).toBe(2520);
  });

  it("skips credits that end earlier to their end", async () => {
    const { c, video, at } = await playing([MIDDLE], { creditsSkip: "auto" });
    at(2_000_000);
    expect(video.st.currentTime).toBe(2100);
    expect(c.segment).toBeUndefined();
  });

  it("hides the button once the video has ended", async () => {
    const { c, video, at } = await playing([CREDITS]);
    at(2_510_000);
    expect(c.segment).toBeDefined();
    video.st.ended = true;
    video.fire("ended");
    await settle();
    expect(c.segment).toBeUndefined();
  });

  it("skips again in what plays next", async () => {
    const NEXT = "0190a000-0000-7000-8000-00000000000a";
    const UP_NEXT = `GET /profiles/0190a000-0000-7000-8000-000000000002/up-next/${ITEM}`;
    const { c, video, at } = await playing(
      [INTRO],
      { introSkip: "auto" },
      { askNext: true },
      {
        [UP_NEXT]: () => json({ itemId: NEXT, kind: "episode", title: "Next" }),
        [`GET /items/${NEXT}`]: () => json({ id: NEXT, kind: "movie", parsedTitle: "Next" }),
      },
    );
    at(60_000);
    expect(video.st.currentTime).toBe(150);
    video.st.ended = true;
    video.fire("ended");
    await settle();
    expect(c.phase).toBe("up-next");
    await c.playNext();
    await settle();
    video.st.ended = false;
    at(60_000);
    expect(video.st.currentTime).toBe(150);
  });
});

describe("throughput", () => {
  const THROUGHPUT = `PUT /playback/sessions/${SESSION}/throughput`;
  const EVENTS = `POST /playback/sessions/${SESSION}/events`;
  const sent = (calls: Call[], key: string) =>
    calls.filter((x) => x.key === key).map((x) => x.body);

  async function rolling(start: unknown, answers: Record<string, Answer> = {}) {
    const s = setup(
      start,
      {},
      {
        [THROUGHPUT]: () => json({ action: "continue", stream: start }),
        [EVENTS]: () => json({ action: "continue", stream: start }),
        ...answers,
      },
    );
    Object.defineProperty(s.video.v, "buffered", {
      value: { length: 1, start: () => 0, end: () => 100 },
    });
    await s.c.open(s.video.v);
    s.video.st.readyState = 4;
    s.video.fire("loadeddata");
    s.video.st.currentTime = 90;
    s.video.fire("timeupdate");
    s.video.fire("playing");
    return s;
  }

  it("reports every ten seconds while playing, with hls.js's estimate and the rung in use", async () => {
    const { calls, video } = await rolling(hlsStream());
    const h = FakeHls.made[0] as FakeHls & { bandwidthEstimate: number; currentLevel: number };
    h.levels = [
      { height: 720, bitrate: 3e6 },
      { height: 1080, bitrate: 8e6 },
    ];
    h.bandwidthEstimate = 12_345_678.9;
    h.currentLevel = 1;
    await vi.advanceTimersByTimeAsync(9_999);
    expect(sent(calls, THROUGHPUT)).toEqual([]);
    await vi.advanceTimersByTimeAsync(1);
    expect(sent(calls, THROUGHPUT)).toEqual([
      {
        measuredBitrate: 12_345_679,
        bufferMs: 10_000,
        stallCount: 0,
        rungHeight: 1080,
        rungBitrate: 8_000_000,
        positionMs: 90_000,
      },
    ]);
    video.v.pause();
    await vi.advanceTimersByTimeAsync(30_000);
    expect(sent(calls, THROUGHPUT)).toHaveLength(1);
  });

  it("reports a file's buffer with no estimate, on the negotiated rung", async () => {
    const { calls } = await rolling(stream());
    await vi.advanceTimersByTimeAsync(10_000);
    expect(sent(calls, THROUGHPUT)).toEqual([
      {
        measuredBitrate: 0,
        bufferMs: 10_000,
        stallCount: 0,
        rungHeight: 1080,
        rungBitrate: 8_000_000,
        positionMs: 90_000,
      },
    ]);
  });

  it("reports each stall at once, as an event and in the throughput, counting them", async () => {
    const { calls, video } = await rolling(stream());
    video.fire("waiting");
    await settle();
    video.fire("playing");
    video.fire("waiting");
    await settle();
    expect(sent(calls, EVENTS)).toEqual([
      { kind: "stall", positionMs: 90_000 },
      { kind: "stall", positionMs: 90_000 },
    ]);
    expect(sent(calls, THROUGHPUT).map((b) => (b as { stallCount: number }).stallCount)).toEqual([
      1, 2,
    ]);
  });

  it("counts no wait before the picture starts, or while seeking, as a stall", async () => {
    const s = setup(
      stream(),
      {},
      { [EVENTS]: () => json({ action: "continue", stream: stream() }) },
    );
    await s.c.open(s.video.v);
    s.video.fire("waiting");
    s.video.fire("playing");
    Object.defineProperty(s.video.v, "seeking", { value: true });
    s.video.fire("waiting");
    await settle();
    expect(keys(s.calls)).not.toContain(EVENTS);
  });

  it("names the level hls.js switches to, until another stream plays", async () => {
    const floor = hlsStream({ positionMs: 95_000, streamUrl: "/api/v2/streams/k/1/master.m3u8" });
    const { c } = await rolling(hlsStream(), {
      [THROUGHPUT]: () => json({ action: "restart", stream: floor }),
    });
    const h = FakeHls.made[0];
    h.levels = [
      { height: 720, bitrate: 3e6 },
      { height: 1080, bitrate: 8e6 },
    ];
    const changed = vi.fn();
    c.subscribe(changed);
    h.handlers[FakeHls.Events.LEVEL_SWITCHED]("", { level: 0 });
    expect(c.level).toEqual({ height: 720, bitrate: 3e6 });
    expect(changed).toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(10_000);
    expect(FakeHls.made).toHaveLength(2);
    expect(c.level).toBeUndefined();
  });

  it("closes with the session's notice once its throughput report finds it gone", async () => {
    const { c, calls } = await rolling(stream(), {
      [THROUGHPUT]: () => json({ code: "not_found" }, 404),
      [`GET /playback/sessions/${SESSION}`]: { id: SESSION, movedToDeviceName: "Living Room" },
    });
    await vi.advanceTimersByTimeAsync(10_000);
    expect(keys(calls).filter((k) => k === `GET /playback/sessions/${SESSION}`)).toHaveLength(1);
    expect(c.notice).toBe("Moved to Living Room");
  });

  it("reads no session when a throughput report fails otherwise", async () => {
    const { c, calls, report } = await rolling(stream(), {
      [THROUGHPUT]: () => json({ code: "unavailable" }, 503),
    });
    await vi.advanceTimersByTimeAsync(10_000);
    expect(report).toHaveBeenCalledWith("player.throughput", expect.anything());
    expect(keys(calls)).not.toContain(`GET /playback/sessions/${SESSION}`);
    expect(c.notice).toBeUndefined();
  });

  it("plays the stream a throughput answer restarts with", async () => {
    const floor = hlsStream({ positionMs: 95_000, streamUrl: "/api/v2/streams/k/1/master.m3u8" });
    const { c } = await rolling(hlsStream(), {
      [THROUGHPUT]: () => json({ action: "restart", stream: floor }),
    });
    await vi.advanceTimersByTimeAsync(10_000);
    expect(FakeHls.made).toHaveLength(2);
    expect(FakeHls.made[1].config).toMatchObject({ startPosition: 95 });
    expect(c.stream?.streamUrl).toBe("/api/v2/streams/k/1/master.m3u8");
  });
});

describe("device groups", () => {
  const DISPLAY = `PUT /playback/sessions/${SESSION}/display`;
  const ROUTE = `PUT /playback/sessions/${SESSION}/audio-route`;
  const display = { width: 3840, height: 2160, refreshRate: 60, hdrFormats: ["hdr10"] };

  /** A watcher the test fires, counting its subscriptions and what they stopped. */
  function watcher() {
    const w = {
      subscribed: 0,
      stopped: 0,
      fire: undefined as undefined | ((c: Record<string, unknown>) => void),
    };
    const watch = (onChange: (c: Record<string, unknown>) => void) => {
      w.subscribed++;
      w.fire = onChange;
      return () => {
        w.stopped++;
        w.fire = undefined;
      };
    };
    return { w, watch };
  }

  async function playing(start: unknown, answers: Record<string, Answer> = {}) {
    const { w, watch } = watcher();
    const s = setup(
      start,
      { watchGroups: watch as ControllerOptions["watchGroups"] },
      { [DISPLAY]: () => json({ action: "continue", stream: start }), ...answers },
    );
    await s.c.open(s.video.v);
    s.video.st.currentTime = 90;
    s.video.fire("timeupdate");
    s.video.fire("playing");
    return { ...s, w };
  }

  it("watches while a stream plays, not before", async () => {
    const { w, watch } = watcher();
    const s = setup(stream(), { watchGroups: watch as ControllerOptions["watchGroups"] });
    const opening = s.c.open(s.video.v);
    expect(w.subscribed).toBe(0);
    await opening;
    expect(w.subscribed).toBe(1);
  });

  it("sends a changed group at the position reached", async () => {
    const { c, calls, w } = await playing(stream());
    w.fire!({ display });
    await settle();
    const after = calls.slice(calls.findIndex((x) => x.key === "POST /playback/sessions") + 1);
    expect(after.filter((x) => x.key === POSITION || x.key === DISPLAY)).toEqual([
      expect.objectContaining({ key: POSITION, body: { positionMs: 90_000, paused: false } }),
      expect.objectContaining({ key: DISPLAY, body: display }),
    ]);
    expect(keys(calls)).not.toContain(ROUTE);
    expect(c.phase).toBe("playing");
  });

  it("plays the stream a group's restart answer brings, under adjusting", async () => {
    const floor = hlsStream({ positionMs: 95_000, streamUrl: "/api/v2/streams/k/1/master.m3u8" });
    const { c, video, w } = await playing(hlsStream(), {
      [DISPLAY]: () => json({ action: "restart", stream: floor }),
    });
    const plays = vi.mocked(video.v.play).mock.calls.length;
    w.fire!({ display });
    await settle();
    expect(FakeHls.made).toHaveLength(2);
    expect(FakeHls.made[1].config).toMatchObject({ startPosition: 95 });
    expect(c.stream?.streamUrl).toBe(floor.streamUrl);
    expect(video.v.play).toHaveBeenCalledTimes(plays + 1);
  });

  it("keeps a paused video paused where it was when a group's restart answer brings a new stream", async () => {
    const two = stream({ positionMs: 100_000, streamUrl: "/api/v2/streams/k/1/file" });
    const { c, calls, video, w } = await playing(stream(), {
      [DISPLAY]: () => json({ action: "restart", stream: two }),
    });
    video.v.pause();
    await settle();
    const plays = vi.mocked(video.v.play).mock.calls.length;
    w.fire!({ display });
    await settle();
    expect(video.v.getAttribute("src")).toBe(`${BASE}${two.streamUrl}`);
    expect(video.st.paused).toBe(true);
    expect(video.v.play).toHaveBeenCalledTimes(plays);
    expect(c.positionMs).toBe(100_000);
    const at = calls.findIndex((x) => x.key === DISPLAY);
    expect(calls[at - 1]).toMatchObject({ key: POSITION, body: { paused: true } });
  });

  it("keeps playing a stream a group's continue answer leaves", async () => {
    const { c, w } = await playing(hlsStream());
    w.fire!({ display });
    await settle();
    expect(FakeHls.made).toHaveLength(1);
    expect(c.phase).toBe("playing");
  });

  it("reports a group the server refused, and plays on", async () => {
    const { c, w, report } = await playing(stream(), { [DISPLAY]: () => json({}, 500) });
    w.fire!({ display });
    await settle();
    expect(report).toHaveBeenCalledWith("player.groups", expect.anything());
    expect(c.phase).toBe("playing");
  });

  it("sends nothing once closed", async () => {
    const { c, calls, w } = await playing(stream());
    const fire = w.fire!;
    await c.close();
    fire({ display });
    await settle();
    expect(keys(calls)).not.toContain(DISPLAY);
  });

  it("stops watching as the stream changes and as the player closes, watching the new stream once", async () => {
    const floor = hlsStream({ positionMs: 95_000, streamUrl: "/api/v2/streams/k/1/master.m3u8" });
    const { c, w } = await playing(hlsStream(), {
      [DISPLAY]: () => json({ action: "restart", stream: floor }),
    });
    expect([w.subscribed, w.stopped]).toEqual([1, 0]);
    w.fire!({ display });
    await settle();
    expect([w.subscribed, w.stopped]).toEqual([2, 1]);
    await c.close();
    expect([w.subscribed, w.stopped]).toEqual([2, 2]);
  });
});

describe("foreignLevels", () => {
  it("names the levels of another video family or audio codec, highest first", () => {
    const levels = [
      { videoCodec: "hvc1.2.4.L150.B0", audioCodec: "mp4a.40.2" },
      { videoCodec: "avc1.640028", audioCodec: "mp4a.40.2" },
      { videoCodec: "avc1.64001f", audioCodec: "mp4a.40.2" },
      { videoCodec: "avc1.4d401f", audioCodec: "ac-3" },
      {},
    ];
    expect(foreignLevels(levels, 1)).toEqual([3, 0]);
    expect(foreignLevels(levels, -1)).toEqual([3, 2, 1]);
    expect(foreignLevels([], 0)).toEqual([]);
  });
});
