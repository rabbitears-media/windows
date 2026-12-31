import { describe, expect, it, vi } from "vitest";
import type { Snapshot } from "../src/shared/player/capabilities";
import { Playback, srtToVtt } from "../src/shared/player/playback";
import { fakeServer, json } from "./support";

const SESSION = "0190a000-0000-7000-8000-000000000007";
const PROFILE = "0190a000-0000-7000-8000-000000000002";
const ITEM = "0190a000-0000-7000-8000-000000000005";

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
  rungs: [],
  sidecars: [],
  ...over,
});
const snap = {
  decoder: { audioCodecs: ["aac"] },
  display: {},
  audioRoute: {},
  network: { discoveredLocally: true },
} as unknown as Snapshot;

/** An answer held until the test gives it. */
function held() {
  let give!: (r: Response) => void;
  const p = new Promise<Response>((r) => (give = r));
  return { answer: () => p, give };
}

const tick = () => new Promise((r) => setTimeout(r, 0));

const options = (over = {}) => ({
  profileId: PROFILE,
  itemId: ITEM,
  snapshot: async () => snap,
  ...over,
});

describe("Playback", () => {
  it("starts without positionMs so the server resumes from watch state", async () => {
    const { api, calls } = fakeServer({ "POST /playback/sessions": () => json(stream(), 201) });
    const s = await new Playback(api, options()).start();
    expect(s.positionMs).toBe(90_000);
    expect(calls[0].body).toEqual({ profileId: PROFILE, itemId: ITEM, snapshot: snap });
  });

  it("sends a given position, 0 included, which starts from the beginning", async () => {
    const { api, calls } = fakeServer({ "POST /playback/sessions": () => json(stream(), 201) });
    await new Playback(api, options({ positionMs: 0 })).start();
    await new Playback(api, options({ positionMs: 61_234.6 })).start();
    expect(calls[0].body).toMatchObject({ positionMs: 0 });
    expect(calls[1].body).toMatchObject({ positionMs: 61_235 });
  });

  it("reports a rounded position and whether it is paused, answering the status", async () => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`PUT /playback/sessions/${SESSION}/position`]: null,
    });
    const pb = new Playback(api, options());
    await pb.start();
    expect(await pb.position(12_345.6)).toBe(204);
    expect(await pb.position(-3, true)).toBe(204);
    expect(calls.slice(1).map((c) => [c.key, c.body])).toEqual([
      [`PUT /playback/sessions/${SESSION}/position`, { positionMs: 12_346, paused: false }],
      [`PUT /playback/sessions/${SESSION}/position`, { positionMs: 0, paused: true }],
    ]);
  });

  it("ends the session with its final position", async () => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`DELETE /playback/sessions/${SESSION}`]: null,
    });
    const pb = new Playback(api, options());
    await pb.start();
    await pb.end(301_000.4);
    expect(calls[1]).toMatchObject({
      key: `DELETE /playback/sessions/${SESSION}`,
      params: { positionMs: "301000" },
    });
  });

  it("ends nothing when no session started", async () => {
    const { api, calls } = fakeServer({});
    await new Playback(api, options()).end(5000);
    expect(calls).toEqual([]);
  });

  it("starts again where it was when the server ended the session during a long pause", async () => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`PUT /playback/sessions/${SESSION}/position`]: () => json({ code: "not_found" }, 404),
      [`GET /playback/sessions/${SESSION}`]: { id: SESSION, itemId: ITEM },
    });
    const pb = new Playback(api, options());
    await pb.start();
    const u = await pb.resume(700_000);
    expect(u?.action).toBe("restart");
    expect(calls.map((c) => c.key)).toEqual([
      "POST /playback/sessions",
      `PUT /playback/sessions/${SESSION}/position`,
      `GET /playback/sessions/${SESSION}`,
      "POST /playback/sessions",
    ]);
    expect(calls[3].body).toMatchObject({ positionMs: 700_000 });
  });

  it("says where another device took the session with Move here, starting none", async () => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`PUT /playback/sessions/${SESSION}/position`]: () => json({ code: "not_found" }, 404),
      [`POST /playback/sessions/${SESSION}/events`]: () => json({ code: "not_found" }, 404),
      [`GET /playback/sessions/${SESSION}`]: {
        id: SESSION,
        itemId: ITEM,
        movedToDeviceName: "Living Room",
      },
    });
    const pb = new Playback(api, options());
    await pb.start();
    await expect(pb.resume(700_000)).rejects.toThrow("Moved to Living Room");
    await expect(pb.failed(700_000, "media error")).rejects.toThrow("Moved to Living Room");
    expect(calls.filter((c) => c.key === "POST /playback/sessions")).toHaveLength(1);
  });

  it.each([
    [{ endMessage: "Maintenance" }, "Stopped by the server’s admin: Maintenance"],
    [{}, "Stopped by the server’s admin."],
  ])("says the server's admin stopped the session, starting none: %o", async (said, notice) => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`PUT /playback/sessions/${SESSION}/position`]: () => json({ code: "not_found" }, 404),
      [`POST /playback/sessions/${SESSION}/events`]: () => json({ code: "not_found" }, 404),
      [`GET /playback/sessions/${SESSION}`]: {
        id: SESSION,
        itemId: ITEM,
        endReason: "admin",
        ...said,
      },
    });
    const pb = new Playback(api, options());
    await pb.start();
    await expect(pb.resume(700_000)).rejects.toMatchObject({ message: notice });
    await expect(pb.failed(700_000, "media error")).rejects.toMatchObject({ message: notice });
    expect(calls.filter((c) => c.key === "POST /playback/sessions")).toHaveLength(1);
  });

  it("plays on without starting again when the session is still open", async () => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`PUT /playback/sessions/${SESSION}/position`]: null,
    });
    const pb = new Playback(api, options());
    await pb.start();
    expect(await pb.resume(700_000)).toBeUndefined();
    expect(calls).toHaveLength(2);
  });

  it("moves down the plan on a client failure and gives up when none is left", async () => {
    const down = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`POST /playback/sessions/${SESSION}/events`]: () =>
        json({
          action: "restart",
          stream: stream({ streamKind: "hls", streamUrl: "/api/v2/streams/k/1/master.m3u8" }),
        }),
    });
    const pb = new Playback(down.api, options());
    await pb.start();
    expect((await pb.failed(5000.2, "decode error"))?.stream.streamKind).toBe("hls");
    expect(pb.stream.streamKind).toBe("hls");
    expect(down.calls[1].body).toEqual({
      kind: "client_failure",
      positionMs: 5000,
      reason: "decode error",
    });
    const out = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`POST /playback/sessions/${SESSION}/events`]: () => json({ code: "conflict" }, 409),
    });
    const last = new Playback(out.api, options());
    await last.start();
    expect(await last.failed(0, "x")).toBeUndefined();
  });

  it("changes tracks with the whole selection and keeps it for a later start", async () => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`PUT /playback/sessions/${SESSION}/position`]: null,
      [`PUT /playback/sessions/${SESSION}/tracks`]: () =>
        json({ action: "continue", stream: stream() }),
    });
    const pb = new Playback(api, options());
    await pb.start();
    const sel = { audioTrackId: "a", subtitleTrackId: "s" };
    expect((await pb.tracks(sel, 1000)).action).toBe("continue");
    expect(calls.map((c) => c.key).slice(1)).toEqual([
      `PUT /playback/sessions/${SESSION}/position`,
      `PUT /playback/sessions/${SESSION}/tracks`,
    ]);
    expect(calls[2].body).toEqual(sel);
    await pb.start();
    expect(calls[3].body).toMatchObject(sel);
  });

  it("keeps the selection before a refused pick for a later start", async () => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`PUT /playback/sessions/${SESSION}/position`]: null,
      [`PUT /playback/sessions/${SESSION}/tracks`]: () => json({ code: "unavailable" }, 503),
    });
    const pb = new Playback(api, options({ audioTrackId: "a", subtitleTrackId: "s" }));
    await pb.start();
    await expect(pb.tracks({ audioTrackId: "a", subtitleTrackId: "t" }, 1000)).rejects.toThrow();
    await pb.start();
    expect(calls.at(-1)?.body).toMatchObject({ audioTrackId: "a", subtitleTrackId: "s" });
  });

  it("keeps a later pick when an earlier one is refused", async () => {
    const answers = [held(), held()];
    let n = 0;
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`PUT /playback/sessions/${SESSION}/position`]: null,
      [`PUT /playback/sessions/${SESSION}/tracks`]: () => answers[n++].answer(),
    });
    const pb = new Playback(api, options({ subtitleTrackId: "s" }));
    await pb.start();
    const first = pb.tracks({ subtitleTrackId: "t" }, 1000);
    const second = pb.tracks({ subtitleTrackId: "u" }, 1000);
    await vi.waitFor(() => expect(n).toBe(2));
    answers[0].give(json({ code: "unavailable" }, 503));
    await expect(first).rejects.toThrow();
    answers[1].give(json({ action: "continue", stream: stream() }));
    await second;
    await pb.start();
    expect(calls.at(-1)?.body).toMatchObject({ subtitleTrackId: "u" });
  });
});

describe("Playback groups", () => {
  const POS = `PUT /playback/sessions/${SESSION}/position`;
  const DISPLAY = `PUT /playback/sessions/${SESSION}/display`;
  const ROUTE = `PUT /playback/sessions/${SESSION}/audio-route`;
  const NET = `PUT /playback/sessions/${SESSION}/network`;
  const update = (over = {}) => ({ action: "continue", stream: stream(over) });
  const display = { width: 3840, height: 2160, refreshRate: 60, hdrFormats: ["hdr10" as const] };
  const audioRoute = { channels: 6, passthroughCodecs: [] };
  const network = {
    discoveredLocally: true,
    metered: true,
    lowData: false,
    vpn: false,
    auto: true,
  };

  it("reports the position, then sends each changed group to its endpoint, once", async () => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [POS]: null,
      [DISPLAY]: () => json(update()),
      [ROUTE]: () => json(update()),
      [NET]: () => json(update()),
    });
    const pb = new Playback(api, options());
    await pb.start();
    await pb.groups({ display, network }, 700_000);
    expect(calls.slice(1).map((c) => [c.key, c.body])).toEqual([
      [POS, { positionMs: 700_000, paused: false }],
      [DISPLAY, display],
      [NET, network],
    ]);
    await pb.groups({ audioRoute }, 701_000);
    expect(calls.slice(-2).map((c) => c.key)).toEqual([POS, ROUTE]);
  });

  it("reports a change made while paused as paused", async () => {
    const TRACKS = `PUT /playback/sessions/${SESSION}/tracks`;
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [POS]: null,
      [DISPLAY]: () => json(update()),
      [TRACKS]: () => json(update()),
    });
    const pb = new Playback(api, options());
    await pb.start();
    await pb.groups({ display }, 700_000, true);
    await pb.tracks({ subtitleTrackId: "s" }, 701_000, true);
    expect(calls.slice(1).map((c) => [c.key, c.body])).toEqual([
      [POS, { positionMs: 700_000, paused: true }],
      [DISPLAY, display],
      [POS, { positionMs: 701_000, paused: true }],
      [TRACKS, { subtitleTrackId: "s" }],
    ]);
  });

  it("answers restart when any group's answer was, with the latest stream as the session's", async () => {
    const floor = stream({ streamUrl: "/api/v2/streams/k/1/file" });
    const later = stream({ streamUrl: "/api/v2/streams/k/2/file" });
    const { api } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [POS]: null,
      [DISPLAY]: () => json({ action: "restart", stream: floor }),
      [ROUTE]: () => json({ action: "continue", stream: later }),
    });
    const pb = new Playback(api, options());
    await pb.start();
    const u = await pb.groups({ display, audioRoute }, 1000);
    expect(u).toEqual({ action: "restart", stream: later });
    expect(pb.stream.streamUrl).toBe(later.streamUrl);
  });

  it("starts again with a fresh snapshot, sending no group, when the server ended the session", async () => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [POS]: () => json({ code: "not_found" }, 404),
      [`GET /playback/sessions/${SESSION}`]: { id: SESSION, itemId: ITEM },
    });
    const pb = new Playback(api, options());
    await pb.start();
    const u = await pb.groups({ display }, 700_000);
    expect(u?.action).toBe("restart");
    expect(calls.map((c) => c.key)).toEqual([
      "POST /playback/sessions",
      POS,
      `GET /playback/sessions/${SESSION}`,
      "POST /playback/sessions",
    ]);
    expect(calls[3].body).toMatchObject({ positionMs: 700_000, snapshot: snap });
  });
});

describe("Playback once ended", () => {
  const OTHER = "0190a000-0000-7000-8000-000000000008";

  it("starts no new session when the server ended the old one first", async () => {
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`DELETE /playback/sessions/${SESSION}`]: null,
    });
    const pb = new Playback(api, options());
    await pb.start();
    await pb.end(1000);
    expect(await pb.failed(1000, "decode")).toBeUndefined();
    expect(await pb.resume(1000)).toBeUndefined();
    expect(calls.filter((c) => c.key === "POST /playback/sessions")).toHaveLength(1);
  });

  it("ends, once the server answers, a session starting again as it ends, at the final position", async () => {
    const again = held();
    let starts = 0;
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => (starts++ === 0 ? json(stream(), 201) : again.answer()),
      [`DELETE /playback/sessions/${SESSION}`]: null,
      [`DELETE /playback/sessions/${OTHER}`]: null,
    });
    const pb = new Playback(api, options());
    await pb.start();
    const failing = pb.failed(1000, "decode");
    await vi.waitFor(() => expect(starts).toBe(2));
    let ended = false;
    const ending = pb.end(2000).then(() => (ended = true));
    await tick();
    expect(ended).toBe(false);
    again.give(json(stream({ sessionId: OTHER }), 201));
    await ending;
    expect(await failing).toBeUndefined();
    expect(calls.filter((c) => c.key.startsWith("DELETE"))).toMatchObject([
      { key: `DELETE /playback/sessions/${OTHER}`, params: { positionMs: "2000" } },
    ]);
  });

  it("has a second end wait for the first's, ending the session once", async () => {
    const later = held();
    const { api, calls } = fakeServer({
      "POST /playback/sessions": () => json(stream(), 201),
      [`DELETE /playback/sessions/${SESSION}`]: later.answer,
    });
    const pb = new Playback(api, options());
    await pb.start();
    const first = pb.end(2000);
    let second = false;
    void pb.end(1000).then(() => (second = true));
    await tick();
    expect(second).toBe(false);
    later.give(new Response(null, { status: 204 }));
    await first;
    await tick();
    expect(second).toBe(true);
    expect(calls.filter((c) => c.key.startsWith("DELETE"))).toMatchObject([
      { key: `DELETE /playback/sessions/${SESSION}`, params: { positionMs: "2000" } },
    ]);
  });
});

describe("srtToVtt", () => {
  it("adds the header and turns comma milliseconds into dots", () => {
    expect(srtToVtt("1\r\n00:00:01,500 --> 00:00:02,000\r\nHi")).toBe(
      "WEBVTT\n\n1\n00:00:01.500 --> 00:00:02.000\nHi",
    );
  });
});
