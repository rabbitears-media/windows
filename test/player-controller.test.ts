import type Hls from "hls.js";
import { createApi } from "@rabbit-ears/core";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { Snapshot } from "../src/shared/player/capabilities";
import {
  NO_WAY,
  PlayerController,
  foreignLevels,
  type ControllerOptions,
} from "../src/shared/player/controller";
import { LONG_PAUSE_MS, REPORT_MS } from "../src/shared/player/playback";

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

const json =
  (b: unknown, status = 200) =>
  () =>
    new Response(JSON.stringify(b), { status, headers: { "content-type": "application/json" } });
const empty = () => () => new Response(null, { status: 204 });

interface Call {
  key: string;
  query: Record<string, string>;
  body: unknown;
}

function fakeApi(answers: Record<string, () => Response>) {
  const calls: Call[] = [];
  const api = createApi({
    baseUrl: BASE + "/api/v2",
    fetch: async (req) => {
      const url = new URL(req.url);
      const key = `${req.method} ${url.pathname.replace("/api/v2", "")}`;
      const text = req.method === "GET" || req.method === "DELETE" ? "" : await req.text();
      calls.push({
        key,
        query: Object.fromEntries(url.searchParams),
        body: text ? JSON.parse(text) : undefined,
      });
      return answers[key]?.() ?? json({ code: "not_found", message: "Not found" }, 404)();
    },
  });
  return { api, calls };
}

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
  static Events = { ERROR: "hlsError", MANIFEST_PARSED: "hlsManifestParsed" };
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

function setup(
  start: unknown,
  over: Partial<ControllerOptions> = {},
  answers: Record<string, () => Response> = {},
) {
  const { api, calls } = fakeApi({
    "POST /playback/sessions": json(start, 201),
    [`GET /items/${ITEM}`]: json({
      id: ITEM,
      kind: "episode",
      parsedTitle: "x",
      showTitle: "The Show",
      seasonNumber: 2,
      episodeNumber: 5,
      metadata: { title: "Pilot", runtimeMinutes: 42 },
    }),
    [POSITION]: empty(),
    [END]: empty(),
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
        "GET /media-files/0190a000-0000-7000-8000-000000000009": json({
          tracks: [
            { id: "full", kind: "subtitle", forced: false, language: "eng" },
            { id: "frc", kind: "subtitle", forced: true, language: "eng" },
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
        [`PUT /playback/sessions/${SESSION}/tracks`]: json({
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

  it("plays on without a sidecar that fails to load", async () => {
    const { c, video, fetchText } = setup(
      stream({
        sidecars: [{ trackId: "t1", format: "webvtt", forced: false, url: "/api/v2/x.vtt" }],
      }),
    );
    fetchText.mockRejectedValue(new TypeError("down"));
    await c.open(video.v);
    expect(video.v.querySelectorAll("track")).toHaveLength(0);
    expect(video.v.play).toHaveBeenCalled();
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

  it("reports the position every few seconds while playing, and not while paused", async () => {
    const { calls, video } = await playing();
    video.st.currentTime = 95.4;
    await vi.advanceTimersByTimeAsync(REPORT_MS);
    expect(calls.filter((c) => c.key === POSITION).map((c) => c.body)).toEqual([
      { positionMs: 95_400, paused: false },
    ]);
    video.v.pause();
    await settle();
    const before = calls.length;
    await vi.advanceTimersByTimeAsync(REPORT_MS * 3);
    expect(calls.length).toBe(before);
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
    await c.close();
    const before = calls.length;
    document.dispatchEvent(new Event("visibilitychange"));
    await settle();
    expect(calls.length).toBe(before);
    hidden.mockRestore();
  });
});

describe("closing", () => {
  it("ends the session at the position reached and reports nothing after", async () => {
    const { c, calls, video } = setup(stream());
    await c.open(video.v);
    video.st.currentTime = 123.4;
    video.fire("timeupdate");
    await c.close();
    expect(calls.at(-1)).toMatchObject({ key: END, query: { positionMs: "123400" } });
    expect(video.v.getAttribute("src")).toBeNull();
    const before = calls.length;
    await vi.advanceTimersByTimeAsync(REPORT_MS * 3);
    expect(calls.length).toBe(before);
    expect(c.phase).toBe("closed");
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
    expect(calls.at(-1)).toMatchObject({ key: END, query: { positionMs: "2520000" } });
  });

  it("ends a session the server answers after the viewer has left, without playing it", async () => {
    let answer!: () => void;
    const { c, calls, video } = setup(stream(), {
      snapshot: () => new Promise((r) => (answer = () => r(snap))),
    });
    const opening = c.open(video.v);
    await c.close();
    answer();
    await opening;
    expect(keys(calls).filter((k) => k !== `GET /items/${ITEM}`)).toEqual([
      "POST /playback/sessions",
      END,
    ]);
    expect(video.v.play).not.toHaveBeenCalled();
  });
});

describe("failure", () => {
  it("moves to the server's next entry when the element fails", async () => {
    const { c, calls, video } = setup(
      stream(),
      {},
      {
        [`POST /playback/sessions/${SESSION}/events`]: json({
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
        [`POST /playback/sessions/${SESSION}/events`]: json({ code: "conflict" }, 409),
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

  it("says so when no entry is left", async () => {
    const { c, video } = setup(
      stream(),
      {},
      {
        [`POST /playback/sessions/${SESSION}/events`]: json({ code: "conflict" }, 409),
      },
    );
    await c.open(video.v);
    Object.defineProperty(video.v, "error", { value: { code: 3, message: "decode" } });
    video.fire("error");
    await settle();
    expect(c.phase).toBe("failed");
    expect(c.error).toBe(NO_WAY);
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
