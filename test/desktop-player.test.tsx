import { createApi } from "@rabbit-ears/core";
import { act, cleanup, fireEvent, render } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { NavContext, type Nav } from "../src/desktop/nav";
import { PlayerPage } from "../src/desktop/screens/player";
import type { AppModel } from "../src/shared/app/model";
import { ModelProvider } from "../src/shared/ui/model-context";

const BASE = "http://192.168.1.20:8477";
const SESSION = "0190a000-0000-7000-8000-000000000007";
const ITEM = "0190a000-0000-7000-8000-000000000005";
const PROFILE = "0190a000-0000-7000-8000-000000000002";

const json =
  (b: unknown, status = 200) =>
  () =>
    new Response(JSON.stringify(b), { status, headers: { "content-type": "application/json" } });

function world() {
  const calls: string[] = [];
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
        positionMs: 0,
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
      const key = `${req.method} ${new URL(req.url).pathname.replace("/api/v2", "")}`;
      calls.push(key);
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
    url: () => undefined,
    fetch: vi.fn(async () => new Response("WEBVTT")),
    fail: vi.fn(),
  } as unknown as AppModel;
  const nav: Nav = { push: vi.fn(), back: vi.fn(), section: vi.fn() };
  const view = render(
    <ModelProvider model={model}>
      <NavContext.Provider value={nav}>
        <PlayerPage params={{ id: ITEM }} />
      </NavContext.Provider>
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
    video.dispatchEvent(new Event("playing"));
  });
  video.pause = vi.fn(() => {
    if (st.paused) return;
    st.paused = true;
    video.dispatchEvent(new Event("pause"));
  });
  return { calls, nav, video, st, view };
}

const flush = () => act(() => vi.advanceTimersByTimeAsync(10));
const press = (key: string) =>
  act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { key })));

beforeEach(() => {
  vi.useFakeTimers({
    toFake: ["setTimeout", "clearTimeout", "setInterval", "clearInterval", "Date"],
  });
});
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("PlayerPage", () => {
  it("toggles with Space and K, and skips by the profile's amounts with the arrows, J and L", async () => {
    const { video, st } = world();
    await flush();
    // It plays once the stream is attached.
    expect(st.paused).toBe(false);
    await press(" ");
    expect(st.paused).toBe(true);
    await press("K");
    expect(st.paused).toBe(false);
    st.currentTime = 100;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    await press("l");
    expect(st.currentTime).toBe(130);
    await press("ArrowLeft");
    expect(st.currentTime).toBe(115);
    // A skip keeps playing as it was.
    expect(st.paused).toBe(false);
    await press("k");
    expect(st.paused).toBe(true);
    await press("j");
    expect(st.currentTime).toBe(100);
    expect(st.paused).toBe(true);
  });

  it("hides the controls 3 s after the mouse last moved while playing", async () => {
    const { view } = world();
    await flush();
    const overlay = () => view.container.querySelector(".player-overlay")!;
    await act(() => vi.advanceTimersByTimeAsync(2900));
    expect(overlay().classList.contains("hidden")).toBe(false);
    await act(() => vi.advanceTimersByTimeAsync(200));
    expect(overlay().classList.contains("hidden")).toBe(true);
    await act(
      async () =>
        void view.container.firstElementChild!.dispatchEvent(
          new MouseEvent("mousemove", { bubbles: true }),
        ),
    );
    expect(overlay().classList.contains("hidden")).toBe(false);
  });

  it("brings hidden controls back on a tap, without pausing; a tap with them shown pauses", async () => {
    const { view, video, st } = world();
    await flush();
    await act(() => vi.advanceTimersByTimeAsync(3100));
    const overlay = view.container.querySelector(".player-overlay")!;
    expect(overlay.classList.contains("hidden")).toBe(true);
    const tap = () =>
      act(async () => {
        fireEvent.pointerDown(video, { pointerType: "touch" });
        fireEvent.click(video);
      });
    await tap();
    expect(overlay.classList.contains("hidden")).toBe(false);
    expect(st.paused).toBe(false);
    await tap();
    expect(st.paused).toBe(true);
  });

  it("turns the volume down and up by a tenth with Down and Up, and mutes with M", async () => {
    const { video, view } = world();
    await flush();
    await press("ArrowDown");
    await press("ArrowDown");
    expect(video.volume).toBeCloseTo(0.8);
    await press("ArrowUp");
    expect(video.volume).toBeCloseTo(0.9);
    await press("m");
    expect(video.muted).toBe(true);
    expect(view.getByRole("button", { name: "Unmute" })).toBeTruthy();
  });

  it("leaves on Escape, ending the session", async () => {
    const { calls, nav } = world();
    await flush();
    await press("Escape");
    await flush();
    expect(nav.back).toHaveBeenCalled();
    expect(calls).toContain(`DELETE /playback/sessions/${SESSION}`);
  });

  it("names the title on Windows' media controls, whose keys play, pause and skip", async () => {
    vi.stubGlobal(
      "MediaMetadata",
      class {
        constructor(public init: MediaMetadataInit) {}
      },
    );
    const handlers = new Map<string, (() => void) | null>();
    const session = {
      metadata: null as unknown,
      playbackState: "none",
      setActionHandler: (a: string, h: (() => void) | null) => handlers.set(a, h),
    };
    Object.defineProperty(navigator, "mediaSession", { value: session, configurable: true });
    const { st, video } = world();
    await flush();
    expect((session.metadata as { init: MediaMetadataInit }).init.title).toBe("Sprite Fright");
    await act(async () => handlers.get("pause")!());
    expect(st.paused).toBe(true);
    await act(async () => handlers.get("play")!());
    expect(st.paused).toBe(false);
    st.currentTime = 100;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    await act(async () => handlers.get("seekforward")!());
    expect(st.currentTime).toBe(130);
    await act(async () => handlers.get("pause")!());
    expect(st.paused).toBe(true);
    cleanup();
    expect(handlers.get("play")).toBeNull();
  });
});
