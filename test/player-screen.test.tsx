import { createApi } from "@rabbit-ears/core";
import { act, cleanup, render } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { AppModel } from "../src/shared/app/model";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/xbox/model-context";
import { NavProvider, dispatch, type Nav } from "../src/xbox/nav";
import { PlayerScreen } from "../src/xbox/screens/player";

const BASE = "http://192.168.1.20:8096";
const SESSION = "0190a000-0000-7000-8000-000000000007";
const ITEM = "0190a000-0000-7000-8000-000000000005";
const PROFILE = "0190a000-0000-7000-8000-000000000002";

const json =
  (b: unknown, status = 200) =>
  () =>
    new Response(JSON.stringify(b), { status, headers: { "content-type": "application/json" } });

interface Call {
  key: string;
  query: Record<string, string>;
  body: unknown;
}

function world(params: Record<string, string>) {
  const calls: Call[] = [];
  const answers: Record<string, () => Response> = {
    "POST /playback/sessions": json(
      {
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
        positionMs: 60_000,
        negotiated: { verdict: "direct_play", width: 1920, height: 1080, bitrate: 8e6 },
        rungs: [],
        sidecars: [],
      },
      201,
    ),
    [`GET /items/${ITEM}`]: json({ id: ITEM, kind: "movie", parsedTitle: "Sprite Fright" }),
    [`PUT /playback/sessions/${SESSION}/position`]: () => new Response(null, { status: 204 }),
    [`DELETE /playback/sessions/${SESSION}`]: () => new Response(null, { status: 204 }),
  };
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
      return answers[key]?.() ?? json({ message: "Not found" }, 404)();
    },
  });
  const model = {
    api,
    base: BASE,
    profile: { id: PROFILE, skipBackSeconds: 15, skipForwardSeconds: 30 },
    phase: { kind: "browsing" },
    me: undefined,
    subscribe: () => () => {},
    fetch: vi.fn(async () => new Response("WEBVTT")),
    fail: vi.fn(),
  } as unknown as AppModel;
  const nav: Nav = { push: vi.fn(), pop: vi.fn(), tab: vi.fn() };
  const view = render(
    <ModelProvider model={model}>
      <NavProvider nav={nav}>
        <PlayerScreen params={params} />
      </NavProvider>
    </ModelProvider>,
  );
  const video = view.container.querySelector("video")!;
  const st = { paused: true, currentTime: 0, duration: 600 };
  Object.defineProperties(video, {
    paused: { get: () => st.paused },
    currentTime: { get: () => st.currentTime, set: (x: number) => (st.currentTime = x) },
    duration: { get: () => st.duration },
  });
  video.play = vi.fn(async () => {
    if (!st.paused) return;
    st.paused = false;
    video.dispatchEvent(new Event("play"));
  });
  video.pause = vi.fn(() => {
    if (st.paused) return;
    st.paused = true;
    video.dispatchEvent(new Event("pause"));
  });
  return { calls, nav, video, st, view };
}

const flush = () => act(() => vi.advanceTimersByTimeAsync(10));

beforeEach(() => {
  vi.useFakeTimers({
    toFake: ["setTimeout", "clearTimeout", "setInterval", "clearInterval", "Date"],
  });
  startFocus();
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
});

describe("PlayerScreen", () => {
  it("starts a session for the item, resuming, with the snapshot against the server's host", async () => {
    const { calls, video } = world({ id: ITEM });
    await flush();
    const start = calls.find((c) => c.key === "POST /playback/sessions")!;
    expect(start.body).toMatchObject({ profileId: PROFILE, itemId: ITEM });
    expect(start.body).not.toHaveProperty("positionMs");
    const snapshot = (start.body as { snapshot: Record<string, Record<string, unknown>> }).snapshot;
    expect(Object.keys(snapshot).sort()).toEqual(["audioRoute", "decoder", "display", "network"]);
    expect(snapshot.network.discoveredLocally).toBe(true);
    expect(video.getAttribute("src")).toBe(`${BASE}/api/v2/streams/k/0/file`);
  });

  it("starts from the beginning when the route says 0", async () => {
    const { calls } = world({ id: ITEM, positionMs: "0" });
    await flush();
    expect(calls.find((c) => c.key === "POST /playback/sessions")!.body).toMatchObject({
      positionMs: 0,
    });
  });

  it("shows the title and the time left", async () => {
    const { view, video, st } = world({ id: ITEM });
    await flush();
    st.currentTime = 90;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    expect(view.getByText("Sprite Fright")).toBeTruthy();
    expect(view.getByText("1:30")).toBeTruthy();
    expect(view.getByText("-8:30")).toBeTruthy();
  });

  it("skips by the profile's amount to a pending position that Play seeks to", async () => {
    const { video, st, calls } = world({ id: ITEM });
    await flush();
    st.currentTime = 100;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    await act(async () => void dispatch("forward"));
    expect(st.paused).toBe(true);
    expect(st.currentTime).toBe(100);
    await act(async () => void dispatch("forward"));
    await act(async () => void dispatch("play"));
    expect(st.currentTime).toBe(160);
    expect(st.paused).toBe(false);
    video.dispatchEvent(new Event("seeked"));
    await flush();
    expect(calls.at(-1)).toMatchObject({ body: { positionMs: 160_000 } });
  });

  it("skips with the D-pad on the bar, which has focus from the start", async () => {
    const { video, st } = world({ id: ITEM });
    await flush();
    st.currentTime = 100;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode: 37 })));
    await flush();
    expect(st.paused).toBe(true);
    await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode: 37 })));
    // A second press is a human beat later than the key throttle.
    await act(() => vi.advanceTimersByTimeAsync(200));
    await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode: 13 })));
    await flush();
    expect(st.currentTime).toBe(85);
    expect(st.paused).toBe(false);
  });

  it("keeps focus in the subtitle menu while it stays open past the idle time", async () => {
    const { calls } = world({ id: ITEM });
    await flush();
    const press = async (keyCode: number) => {
      await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode })));
      await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode })));
      await act(() => vi.advanceTimersByTimeAsync(200));
    };
    await press(38);
    await press(13);
    await act(() => vi.advanceTimersByTimeAsync(6000));
    await press(38);
    await press(13);
    expect(calls.find((c) => c.key.endsWith("/tracks"))?.body).toEqual({});
  });

  it("Back cancels a pending position, then ends the session where it is and closes", async () => {
    const { video, st, calls, nav } = world({ id: ITEM });
    await flush();
    st.currentTime = 200;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    await act(async () => void dispatch("rewind"));
    await act(async () => void dispatch("back"));
    expect(nav.pop).not.toHaveBeenCalled();
    expect(st.paused).toBe(false);
    st.currentTime = 201;
    await act(async () => void dispatch("back"));
    await flush();
    expect(nav.pop).toHaveBeenCalledOnce();
    expect(calls.at(-1)).toMatchObject({
      key: `DELETE /playback/sessions/${SESSION}`,
      query: { positionMs: "201000" },
    });
  });
});
