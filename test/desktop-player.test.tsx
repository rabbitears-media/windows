import { act, cleanup, fireEvent, render } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { NavContext, type Nav } from "../src/desktop/nav";
import { PlayerPage } from "../src/desktop/screens/player";
import type { AppModel, Change } from "../src/shared/app/model";
import { LONG_PAUSE_MS } from "../src/shared/player/playback";
import { answerShellClosing } from "../src/shared/platform/host";
import { ModelProvider } from "../src/shared/ui/model-context";
import { fakeServer, json, type Answer, type Call } from "./support";

const BASE = "http://192.168.1.20:8477";
const SESSION = "0190a000-0000-7000-8000-000000000007";
const ITEM = "0190a000-0000-7000-8000-000000000005";
const PROFILE = "0190a000-0000-7000-8000-000000000002";

function world(
  params: Record<string, string> = { id: ITEM },
  more: Record<string, Answer> = {},
  profile: Record<string, unknown> = {},
) {
  const { api, calls } = fakeServer({
    "POST /playback/sessions": () =>
      json(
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
    [`GET /items/${ITEM}`]: () => json({ id: ITEM, kind: "movie", parsedTitle: "Sprite Fright" }),
    [`PUT /playback/sessions/${SESSION}/position`]: () => new Response(null, { status: 204 }),
    [`DELETE /playback/sessions/${SESSION}`]: () => new Response(null, { status: 204 }),
    ...more,
  });
  const active = { id: PROFILE, skipBackSeconds: 15, skipForwardSeconds: 30, ...profile };
  const heard = new Set<(changes: Change[]) => void>();
  const model = {
    api,
    base: BASE,
    profile: active,
    viewer: { api, profile: active },
    phase: { kind: "browsing" },
    me: undefined,
    subscribe: () => () => {},
    url: () => undefined,
    fetch: vi.fn(async () => new Response("WEBVTT")),
    fail: vi.fn(),
    announce: vi.fn(),
    tell: vi.fn(),
    onChange: (l: (changes: Change[]) => void) => (heard.add(l), () => heard.delete(l)),
  } as unknown as AppModel;
  const nav: Nav = { push: vi.fn(), back: vi.fn(), section: vi.fn() };
  const view = render(
    <ModelProvider model={model}>
      <NavContext.Provider value={nav}>
        <PlayerPage params={params} />
      </NavContext.Provider>
    </ModelProvider>,
  );
  const video = view.container.querySelector("video")!;
  const st = { paused: true, currentTime: 0, duration: 600 };
  Object.defineProperties(video, {
    paused: { get: () => st.paused },
    currentTime: { get: () => st.currentTime, set: (x: number) => (st.currentTime = x) },
    duration: { get: () => st.duration },
    // A frame has loaded, so the start window never runs out.
    readyState: { get: () => HTMLMediaElement.HAVE_ENOUGH_DATA },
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
  const announce = (...changes: Change[]) => heard.forEach((l) => l(changes));
  return { calls, nav, video, st, view, model, announce };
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

  it("stays paused on a skip after a long pause", async () => {
    const { st } = world();
    await flush();
    await press(" ");
    expect(st.paused).toBe(true);
    vi.setSystemTime(Date.now() + LONG_PAUSE_MS);
    await press("l");
    await flush();
    expect(st.currentTime).toBe(30);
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

  it("redraws the time as the video plays, not the rest of the page", async () => {
    const { view, video, st, model } = world();
    await flush();
    // The page reads the profile each time it draws.
    let draws = 0;
    const profile = model.profile;
    Object.defineProperty(model, "profile", { get: () => (draws++, profile) });
    st.currentTime = 100;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    expect(view.getByText("1:40")).toBeTruthy();
    expect(view.getByText("-8:20")).toBeTruthy();
    expect(draws).toBe(0);
  });

  it("seeks by the bar paused as it was, its times following a drag", async () => {
    const { view, st } = world();
    await flush();
    await press(" ");
    const bar = view.getByRole("slider", { name: "Seek" });
    bar.getBoundingClientRect = () => ({ left: 0, width: 600 }) as DOMRect;
    const [played, left] = view.container.querySelectorAll(".player-scrub .time");
    await act(async () => fireEvent.pointerDown(bar, { pointerId: 1, clientX: 300 }));
    expect([played.textContent, left.textContent]).toEqual(["5:00", "-5:00"]);
    await act(async () => fireEvent.pointerUp(bar, { pointerId: 1, clientX: 300 }));
    expect(st.currentTime).toBe(300);
    expect(st.paused).toBe(true);
  });

  it("holds the controls while a scrub is held still, and hides them 3 s after it lets go", async () => {
    const { view } = world();
    await flush();
    const overlay = view.container.querySelector(".player-overlay")!;
    const bar = view.getByRole("slider", { name: "Seek" });
    bar.getBoundingClientRect = () => ({ left: 0, width: 600 }) as DOMRect;
    await act(async () => fireEvent.pointerDown(bar, { pointerId: 1, clientX: 300 }));
    await act(() => vi.advanceTimersByTimeAsync(4000));
    expect(overlay.classList.contains("hidden")).toBe(false);
    await act(async () => fireEvent.pointerUp(bar, { pointerId: 1, clientX: 300 }));
    await act(() => vi.advanceTimersByTimeAsync(2900));
    expect(overlay.classList.contains("hidden")).toBe(false);
    await act(() => vi.advanceTimersByTimeAsync(200));
    expect(overlay.classList.contains("hidden")).toBe(true);
  });

  it("hides the controls again when a scrub is cancelled", async () => {
    const { view } = world();
    await flush();
    const overlay = view.container.querySelector(".player-overlay")!;
    const bar = view.getByRole("slider", { name: "Seek" });
    bar.getBoundingClientRect = () => ({ left: 0, width: 600 }) as DOMRect;
    await act(async () => fireEvent.pointerDown(bar, { pointerId: 1, clientX: 300 }));
    await act(async () => fireEvent.pointerCancel(bar, { pointerId: 1 }));
    await act(() => vi.advanceTimersByTimeAsync(3100));
    expect(overlay.classList.contains("hidden")).toBe(true);
  });

  it("leaves the time undrawn while the controls are hidden, showing the time reached as they come back", async () => {
    const { view, video, st } = world();
    await flush();
    await act(() => vi.advanceTimersByTimeAsync(3100));
    const played = view.container.querySelector(".player-scrub .time")!;
    st.currentTime = 100;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    expect(played.textContent).toBe("0:00");
    await act(
      async () =>
        void view.container.firstElementChild!.dispatchEvent(
          new MouseEvent("mousemove", { bubbles: true }),
        ),
    );
    expect(played.textContent).toBe("1:40");
  });

  it("keeps hidden controls from the keyboard, and shows them again on any key", async () => {
    const { view } = world();
    await flush();
    const overlay = view.container.querySelector(".player-overlay")!;
    const back = view.getByRole("button", { name: "Back" });
    back.focus();
    await act(() => vi.advanceTimersByTimeAsync(3100));
    expect(overlay.classList.contains("hidden")).toBe(true);
    expect(overlay.hasAttribute("inert")).toBe(true);
    // Enter can press no control it cannot see.
    expect(document.activeElement).not.toBe(back);
    await press("Tab");
    expect(overlay.classList.contains("hidden")).toBe(false);
    expect(overlay.hasAttribute("inert")).toBe(false);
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

  it("unmutes to the volume it had: Up a step above it, M at it, Down keeping it muted", async () => {
    const { video } = world();
    await flush();
    await press("ArrowDown");
    await press("ArrowDown");
    await press("m");
    await press("ArrowDown");
    expect(video.muted).toBe(true);
    expect(video.volume).toBeCloseTo(0.7);
    await press("ArrowUp");
    expect(video.muted).toBe(false);
    expect(video.volume).toBeCloseTo(0.8);
    await press("m");
    await press("m");
    expect(video.muted).toBe(false);
    expect(video.volume).toBeCloseTo(0.8);
  });

  it("plays at a tenth on M after the volume was dragged to nothing", async () => {
    const { video, view } = world();
    await flush();
    const slider = view.getByRole("slider", { name: "Volume" });
    await act(async () => fireEvent.change(slider, { target: { value: "0" } }));
    expect(view.getByRole("button", { name: "Unmute" })).toBeTruthy();
    await press("m");
    expect(video.muted).toBe(false);
    expect(video.volume).toBeCloseTo(0.1);
    expect(view.getByRole("button", { name: "Mute" })).toBeTruthy();
    expect((slider as HTMLInputElement).value).toBe("0.1");
  });

  it("leaves on Escape, ending the session, and then names what played", async () => {
    const { calls, nav, model } = world();
    await flush();
    await press("Escape");
    await flush();
    expect(nav.back).toHaveBeenCalled();
    expect(calls.map((c) => c.key)).toContain(`DELETE /playback/sessions/${SESSION}`);
    expect(model.announce).toHaveBeenCalledExactlyOnceWith({ id: ITEM });
  });

  it("closes and tells where it went when another device takes the session with Move here", async () => {
    const { view, announce, calls, nav, model } = world(
      { id: ITEM },
      { [`GET /playback/sessions/${SESSION}`]: { id: SESSION, movedToDeviceName: "Living Room" } },
    );
    await flush();
    act(() => announce({ id: ITEM, moved: SESSION }));
    await flush();
    expect(nav.back).toHaveBeenCalledOnce();
    expect(model.tell).toHaveBeenCalledExactlyOnceWith("Moved to Living Room");
    expect(calls.map((c) => c.key)).toContain(`DELETE /playback/sessions/${SESSION}`);
    expect(view.queryByRole("alert")).toBeNull();
  });

  it("closes and tells where it went when the session moved while its end went unheard", async () => {
    const { view, announce, nav, model } = world(
      { id: ITEM },
      { [`GET /playback/sessions/${SESSION}`]: { id: SESSION, movedToDeviceName: "Living Room" } },
    );
    await flush();
    act(() => announce());
    await flush();
    expect(nav.back).toHaveBeenCalledOnce();
    expect(model.tell).toHaveBeenCalledExactlyOnceWith("Moved to Living Room");
    expect(view.queryByRole("alert")).toBeNull();
  });

  it("closes and tells why when the server's admin stops the session", async () => {
    const { view, announce, calls, nav, model } = world(
      { id: ITEM },
      {
        [`GET /playback/sessions/${SESSION}`]: {
          id: SESSION,
          endReason: "admin",
          endMessage: "Maintenance",
        },
      },
    );
    await flush();
    act(() => announce({ id: ITEM, ended: SESSION }));
    await flush();
    expect(nav.back).toHaveBeenCalledOnce();
    expect(model.tell).toHaveBeenCalledExactlyOnceWith(
      "Stopped by the server’s admin: Maintenance",
    );
    expect(calls.map((c) => c.key)).toContain(`DELETE /playback/sessions/${SESSION}`);
    expect(view.queryByRole("alert")).toBeNull();
  });

  it("ends the session as the window closes, then lets the shell close it", async () => {
    const posted: unknown[] = [];
    let tell!: (data: unknown) => void;
    vi.stubGlobal("chrome", {
      webview: {
        addEventListener: (_: string, l: (e: { data: unknown }) => void) =>
          (tell = (data) => l({ data })),
        postMessage: (m: unknown) => posted.push(m),
      },
    });
    answerShellClosing();
    const { calls, model } = world();
    await flush();
    await act(async () => tell({ type: "closing" }));
    await flush();
    expect(calls.map((c) => c.key)).toContain(`DELETE /playback/sessions/${SESSION}`);
    expect(model.announce).toHaveBeenCalledExactlyOnceWith({ id: ITEM });
    expect(posted).toEqual([{ type: "exit" }]);
  });

  it("has the window's close wait for the session end Back began", async () => {
    const posted: unknown[] = [];
    let tell!: (data: unknown) => void;
    vi.stubGlobal("chrome", {
      webview: {
        addEventListener: (_: string, l: (e: { data: unknown }) => void) =>
          (tell = (data) => l({ data })),
        postMessage: (m: unknown) => posted.push(m),
      },
    });
    answerShellClosing();
    let give!: () => void;
    const { view } = world(
      { id: ITEM },
      {
        [`DELETE /playback/sessions/${SESSION}`]: () =>
          new Promise((r) => (give = () => r(new Response(null, { status: 204 })))),
      },
    );
    await flush();
    await act(async () => fireEvent.click(view.getByRole("button", { name: "Back" })));
    // Back pops the page.
    cleanup();
    await act(async () => tell({ type: "closing" }));
    await flush();
    expect(posted).toEqual([]);
    give();
    await flush();
    expect(posted).toEqual([{ type: "exit" }]);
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
      setPositionState: vi.fn(),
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

  it("shows the title's poster on Windows' media controls, read with the device's token", async () => {
    vi.stubGlobal(
      "MediaMetadata",
      class {
        constructor(public init: MediaMetadataInit) {}
      },
    );
    const session = {
      metadata: null as unknown,
      playbackState: "none",
      setActionHandler: () => {},
      setPositionState: vi.fn(),
    };
    Object.defineProperty(navigator, "mediaSession", { value: session, configurable: true });
    const createObjectURL = URL.createObjectURL;
    URL.createObjectURL = vi.fn(() => "blob:poster");
    try {
      const { model } = world(
        { id: ITEM },
        {
          [`GET /items/${ITEM}`]: () =>
            json({
              id: ITEM,
              kind: "movie",
              parsedTitle: "Sprite Fright",
              posterUrl: "/api/v2/items/p/image",
            }),
        },
      );
      Object.assign(model, { url: (p?: string) => p && BASE + p, bearer: "device-token" });
      await flush();
      expect((session.metadata as { init: MediaMetadataInit }).init).toEqual({
        title: "Sprite Fright",
        artwork: [{ src: "blob:poster" }],
      });
      const read = vi
        .mocked(model.fetch)
        .mock.calls.map(([r]) => r)
        .find((r) => r.url === `${BASE}/api/v2/items/p/image`);
      expect(read?.headers.get("Authorization")).toBe("Bearer device-token");
    } finally {
      URL.createObjectURL = createObjectURL;
    }
  });

  it("gives Windows' media controls the position and length, takes their scrub, and clears them", async () => {
    const handlers = new Map<string, ((d?: { seekTime?: number }) => void) | null>();
    const session = {
      metadata: null as unknown,
      playbackState: "none",
      setActionHandler: (a: string, h: ((d?: { seekTime?: number }) => void) | null) =>
        handlers.set(a, h),
      setPositionState: vi.fn(),
    };
    Object.defineProperty(navigator, "mediaSession", { value: session, configurable: true });
    const { st, video } = world();
    await flush();
    // Attached: the length is known, the clock runs at its rate.
    expect(session.setPositionState).toHaveBeenLastCalledWith({
      duration: 600,
      position: 0,
      playbackRate: 1,
    });
    // The system's scrubber seeks as the seek bar does, and the seek reports the new place.
    await act(async () => handlers.get("seekto")!({ seekTime: 250 }));
    expect(st.currentTime).toBe(250);
    await act(async () => void video.dispatchEvent(new Event("seeked")));
    expect(session.setPositionState).toHaveBeenLastCalledWith({
      duration: 600,
      position: 250,
      playbackRate: 1,
    });
    // A pause reports where it stopped.
    st.currentTime = 260;
    await act(async () => handlers.get("pause")!());
    expect(session.setPositionState).toHaveBeenLastCalledWith({
      duration: 600,
      position: 260,
      playbackRate: 1,
    });
    // Moving on is not reported frame by frame.
    const reports = session.setPositionState.mock.calls.length;
    st.currentTime = 261;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    expect(session.setPositionState).toHaveBeenCalledTimes(reports);
    cleanup();
    expect(session.setPositionState).toHaveBeenLastCalledWith();
    expect(handlers.get("seekto")).toBeNull();
  });

  it("leaves Windows' media timeline alone until the length is finite", async () => {
    const session = {
      metadata: null as unknown,
      playbackState: "none",
      setActionHandler: () => {},
      setPositionState: vi.fn(),
    };
    Object.defineProperty(navigator, "mediaSession", { value: session, configurable: true });
    const { st, video } = world({ id: ITEM }, {}, {});
    st.duration = NaN;
    await act(async () => void video.dispatchEvent(new Event("durationchange")));
    await flush();
    for (const call of session.setPositionState.mock.calls)
      expect(call.length === 0 || Number.isFinite(call[0].duration)).toBe(true);
    st.duration = 600;
    await act(async () => void video.dispatchEvent(new Event("durationchange")));
    expect(session.setPositionState).toHaveBeenLastCalledWith({
      duration: 600,
      position: 0,
      playbackRate: 1,
    });
  });

  it("leaves Space to a focused button, and Space and Up and Down to the subtitle menu", async () => {
    const { view, video, st } = world();
    await flush();
    const key = async (el: Element, k: string) => {
      const e = new KeyboardEvent("keydown", { key: k, bubbles: true, cancelable: true });
      await act(async () => void el.dispatchEvent(e));
      return e.defaultPrevented;
    };
    const subtitles = view.getByRole("button", { name: "Subtitles" });
    subtitles.focus();
    expect(await key(subtitles, " ")).toBe(false);
    expect(st.paused).toBe(false);
    await act(async () => fireEvent.click(subtitles));
    const [off, forced] = view.getAllByRole("menuitemradio");
    expect(document.activeElement).toBe(forced);
    expect(await key(forced, " ")).toBe(false);
    expect(st.paused).toBe(false);
    await key(forced, "ArrowDown");
    expect(document.activeElement).toBe(off);
    await key(off, "ArrowUp");
    expect(document.activeElement).toBe(forced);
    expect(video.volume).toBe(1);
    // The seek bar is no button: Space there plays and pauses.
    expect(await key(view.getByRole("slider", { name: "Seek" }), " ")).toBe(true);
    expect(st.paused).toBe(true);
  });

  it("gives focus back to the Subtitles button when its menu closes on Escape or a pick", async () => {
    const { view } = world();
    await flush();
    const subtitles = view.getByRole("button", { name: "Subtitles" });
    // A click puts focus on the button it presses.
    subtitles.focus();
    await act(async () => fireEvent.click(subtitles));
    expect(document.activeElement).toBe(view.getAllByRole("menuitemradio")[1]);
    await press("Escape");
    expect(view.queryByRole("menu")).toBeNull();
    expect(document.activeElement).toBe(subtitles);
    await act(async () => fireEvent.click(subtitles));
    await act(async () => fireEvent.click(view.getAllByRole("menuitemradio")[0]));
    expect(view.queryByRole("menu")).toBeNull();
    expect(document.activeElement).toBe(subtitles);
  });

  it("says so and keeps the subtitles before when the server refuses a pick", async () => {
    const { view, model } = world(
      { id: ITEM },
      { [`PUT /playback/sessions/${SESSION}/tracks`]: () => json({ code: "unavailable" }, 503) },
    );
    await flush();
    await act(async () => fireEvent.click(view.getByRole("button", { name: "Subtitles" })));
    await act(async () => fireEvent.click(view.getByRole("menuitemradio", { name: "Off" })));
    await flush();
    expect(model.fail).toHaveBeenCalledWith(
      "player.tracks",
      expect.anything(),
      "Couldn’t change subtitles.",
    );
    await act(async () => fireEvent.click(view.getByRole("button", { name: "Subtitles" })));
    expect(
      view.getByRole("menuitemradio", { name: "Only for non-English", checked: true }),
    ).toBeTruthy();
  });

  it("names the subtitle choices as the Mac does", async () => {
    const { view } = world();
    await flush();
    await act(async () => fireEvent.click(view.getByRole("button", { name: "Subtitles" })));
    const choices = view.getAllByRole("menuitemradio").map((b) => b.textContent?.trim());
    expect(choices).toEqual(["Off", "Only for non-English"]);
  });

  it("names a subtitle track by its title when the title names the language", async () => {
    const tracks = [
      { id: "a", kind: "subtitle", language: "eng", title: "English SDH", forced: false },
      { id: "b", kind: "subtitle", language: "eng", title: "Commentary", forced: false },
    ];
    const { view } = world(
      { id: ITEM },
      { "GET /media-files/0190a000-0000-7000-8000-000000000009": () => json({ tracks }) },
    );
    await flush();
    await act(async () => fireEvent.click(view.getByRole("button", { name: "Subtitles" })));
    const choices = view.getAllByRole("menuitemradio").map((b) => b.textContent?.trim());
    expect(choices).toEqual(["Off", "Only for non-English", "English SDH", "English Commentary"]);
  });

  it("starts a playlist's row in the playlist, and a collection's movie in the collection", async () => {
    const start = (calls: Call[]) => calls.find((c) => c.key === "POST /playback/sessions")!.body;
    const inPlaylist = world({ id: ITEM, playlist: "p", index: "3" });
    await flush();
    expect(start(inPlaylist.calls)).toMatchObject({ itemId: ITEM, playlistId: "p", index: 3 });
    cleanup();
    const inCollection = world({ id: ITEM, collection: "c", edition: "e", positionMs: "0" });
    await flush();
    const body = start(inCollection.calls);
    expect(body).toMatchObject({ itemId: ITEM, collectionId: "c", editionId: "e", positionMs: 0 });
    expect(body).not.toHaveProperty("index");
  });

  it("names the rung hls.js plays in Auto on the quality pill", async () => {
    const handlers: Record<string, (e: string, d: unknown) => void> = {};
    vi.doMock("hls.js", () => ({
      default: class {
        static Events = {
          ERROR: "hlsError",
          MANIFEST_PARSED: "hlsManifestParsed",
          LEVEL_SWITCHED: "hlsLevelSwitched",
        };
        levels = [
          { width: 1280, height: 720, bitrate: 3e6 },
          { width: 1920, height: 1080, bitrate: 8e6 },
        ];
        on = (e: string, fn: (e: string, d: unknown) => void) => (handlers[e] = fn);
        loadSource() {}
        attachMedia() {}
        destroy() {}
      },
    }));
    vi.stubGlobal("MediaSource", { isTypeSupported: () => true });
    const { view } = world(
      { id: ITEM },
      {
        "POST /playback/sessions": () =>
          json(
            {
              sessionId: SESSION,
              mediaFileId: "0190a000-0000-7000-8000-000000000009",
              entry: {
                position: 0,
                verdict: "video_transcode",
                videoAction: "convert",
                audioAction: "copy",
                subtitleAction: "none",
                bad: false,
              },
              streamUrl: "/api/v2/streams/k/0/master.m3u8",
              streamKind: "hls",
              positionMs: 0,
              auto: true,
              negotiated: { verdict: "video_transcode", width: 1920, height: 1080, bitrate: 8e6 },
              rungs: [],
              sidecars: [],
            },
            201,
          ),
      },
    );
    await flush();
    // hls.js comes by a dynamic import, which takes real time the fake timers do not move.
    await act(() => vi.dynamicImportSettled());
    const pill = () => view.container.querySelector(".player-pill")!.textContent;
    expect(pill()).toBe("1080p · Auto · 8 Mb/s");
    await act(async () => handlers.hlsLevelSwitched("", { level: 0 }));
    expect(pill()).toBe("720p · Auto · 3 Mb/s");
    vi.doUnmock("hls.js");
  });

  describe("at the end", () => {
    const NEXT = "0190a000-0000-7000-8000-00000000000a";
    const UP_NEXT = `GET /profiles/${PROFILE}/up-next/${ITEM}`;
    const next = {
      [UP_NEXT]: () => json({ itemId: NEXT, kind: "episode", title: "The Show · S2 E6 · Next" }),
      [`GET /items/${NEXT}`]: () => json({ id: NEXT, kind: "movie", parsedTitle: "Next one" }),
    };
    const starts = (calls: Call[]) =>
      calls.filter((c) => c.key === "POST /playback/sessions").map((c) => c.body);
    const end = async (video: HTMLVideoElement) => {
      await flush();
      await act(async () => void video.dispatchEvent(new Event("ended")));
      await flush();
    };

    it("offers what plays next and plays it once the countdown runs out", async () => {
      const { video, calls, view, nav } = world({ id: ITEM }, next);
      await end(video);
      expect(view.getByText("Next up: The Show · S2 E6 · Next")).toBeTruthy();
      expect(view.getByText("Plays in 10s")).toBeTruthy();
      await act(() => vi.advanceTimersByTimeAsync(9000));
      expect(view.getByText("Plays in 1s")).toBeTruthy();
      expect(starts(calls)).toHaveLength(1);
      await act(() => vi.advanceTimersByTimeAsync(1000));
      await flush();
      expect(starts(calls).at(-1)).toMatchObject({ itemId: NEXT, positionMs: 0 });
      expect(view.queryByText(/Next up/)).toBeNull();
      expect(nav.back).not.toHaveBeenCalled();
    });

    it("names the next row's place in the playlist under its title", async () => {
      const { video, view } = world(
        { id: ITEM, playlist: "p", index: "3" },
        {
          ...next,
          [UP_NEXT]: () => json({ itemId: NEXT, kind: "movie", title: "Next one", index: 4 }),
          [`GET /profiles/${PROFILE}/playlists/p`]: () =>
            json({
              name: "MCU Chronological",
              itemCount: 27,
            }),
        },
      );
      await end(video);
      const title = view.getByText("Next up: Next one");
      expect(title.nextElementSibling?.textContent).toBe("5 of 27 in MCU Chronological");
    });

    it("plays the next at once on a click of Play now", async () => {
      const { video, calls, view } = world({ id: ITEM }, next);
      await end(video);
      await act(async () => fireEvent.click(view.getByRole("button", { name: "Play now" })));
      await flush();
      expect(starts(calls).at(-1)).toMatchObject({ itemId: NEXT });
    });

    it("takes focus on Play now and leaves its keys to it; Escape closes the player", async () => {
      const { video, calls, view, nav } = world({ id: ITEM }, next);
      await end(video);
      const play = view.getByRole("button", { name: "Play now" });
      expect(document.activeElement).toBe(play);
      for (const key of [" ", "Enter", "ArrowLeft", "k"]) {
        const e = new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true });
        await act(async () => void play.dispatchEvent(e));
        expect(e.defaultPrevented).toBe(false);
      }
      await press("Escape");
      await flush();
      expect(nav.back).toHaveBeenCalledOnce();
      expect(starts(calls)).toHaveLength(1);
    });

    it("closes on Escape even when the subtitle menu was open as the video ended", async () => {
      const { video, view, nav } = world({ id: ITEM }, next);
      await flush();
      await act(async () => fireEvent.click(view.getByRole("button", { name: "Subtitles" })));
      expect(view.getByRole("menu", { name: "Subtitles" })).toBeTruthy();
      await end(video);
      await press("Escape");
      await flush();
      expect(nav.back).toHaveBeenCalledOnce();
    });

    it("closes the player on a tap of Cancel", async () => {
      const { video, calls, view, nav } = world({ id: ITEM }, next);
      await end(video);
      const cancel = view.getByRole("button", { name: "Cancel" });
      await act(async () => {
        fireEvent.pointerDown(cancel, { pointerType: "touch" });
        fireEvent.click(cancel);
      });
      await flush();
      expect(nav.back).toHaveBeenCalledOnce();
      expect(starts(calls)).toHaveLength(1);
    });

    it("waits with the profile's autoplay off, and saves it turned on", async () => {
      const { video, calls, view, model } = world(
        { id: ITEM },
        { ...next, [`PUT /profiles/${PROFILE}/preferences`]: () => json({ autoplay: true }) },
        { autoplay: false },
      );
      await end(video);
      expect(view.queryByText(/Plays in/)).toBeNull();
      await act(() => vi.advanceTimersByTimeAsync(20_000));
      expect(starts(calls)).toHaveLength(1);
      const autoplay = view.getByRole("checkbox", { name: "Autoplay" }) as HTMLInputElement;
      expect(autoplay.checked).toBe(false);
      await act(async () => fireEvent.click(autoplay));
      await flush();
      expect(calls.find((c) => c.key.endsWith("/preferences"))?.body).toEqual({ autoplay: true });
      expect(model.profile?.autoplay).toBe(true);
      expect(autoplay.checked).toBe(true);
      expect(view.getByText("Plays in 10s")).toBeTruthy();
      await act(() => vi.advanceTimersByTimeAsync(10_000));
      await flush();
      expect(starts(calls).at(-1)).toMatchObject({ itemId: NEXT });
    });

    it("shows Next while a title follows, which plays it from its start", async () => {
      const { calls, view, video, st, model } = world({ id: ITEM }, next);
      await flush();
      st.currentTime = 100;
      await act(async () => void video.dispatchEvent(new Event("timeupdate")));
      await act(async () => fireEvent.click(view.getByRole("button", { name: "Next" })));
      await flush();
      expect(starts(calls).at(-1)).toMatchObject({ itemId: NEXT, positionMs: 0 });
      expect(model.announce).toHaveBeenCalledExactlyOnceWith({ id: ITEM });
      expect(view.getByText("Next one")).toBeTruthy();
      expect(view.queryByRole("button", { name: "Next" })).toBeNull();
    });

    it("shows no Next for a play alone, or when nothing follows", async () => {
      const alone = world({ id: ITEM, alone: "1" }, next);
      await flush();
      expect(alone.view.queryByRole("button", { name: "Next" })).toBeNull();
      cleanup();
      const last = world({ id: ITEM }, { [UP_NEXT]: () => new Response(null, { status: 204 }) });
      await flush();
      expect(last.view.queryByRole("button", { name: "Full screen" })).toBeTruthy();
      expect(last.view.queryByRole("button", { name: "Next" })).toBeNull();
    });

    it("asks nothing for a play alone, and closes", async () => {
      const { video, calls, nav } = world({ id: ITEM, alone: "1" }, next);
      await end(video);
      expect(nav.back).toHaveBeenCalledOnce();
      expect(calls.map((c) => c.key)).not.toContain(UP_NEXT);
    });
  });
});

describe("PlayerPage's Skip Intro and Skip Credits", () => {
  const FILE = "GET /media-files/0190a000-0000-7000-8000-000000000009";
  const INTRO = { id: "i", kind: "intro", startMs: 10_000, endMs: 60_000, source: "audio" };
  const CREDITS = { id: "c", kind: "credits", startMs: 570_000, endMs: 598_000, source: "chapter" };
  const withSegments = (profile: Record<string, unknown> = {}) =>
    world(
      { id: ITEM },
      { [FILE]: () => json({ tracks: [], segments: [INTRO, CREDITS] }) },
      profile,
    );
  const playTo = (video: HTMLVideoElement, st: { currentTime: number }, s: number) =>
    act(async () => {
      st.currentTime = s;
      video.dispatchEvent(new Event("timeupdate"));
    });

  it("shows Skip Intro in the intro, over hidden controls too, and skips it on a click", async () => {
    const { view, video, st } = withSegments();
    await flush();
    await playTo(video, st, 5);
    expect(view.queryByRole("button", { name: "Skip Intro" })).toBeNull();
    await act(() => vi.advanceTimersByTimeAsync(3100));
    await playTo(video, st, 12);
    expect(view.container.querySelector(".player-overlay")!.classList).toContain("hidden");
    fireEvent.click(view.getByRole("button", { name: "Skip Intro" }));
    expect(st.currentTime).toBe(60);
    await playTo(video, st, 60);
    expect(view.queryByRole("button", { name: "Skip Intro" })).toBeNull();
  });

  it("skips with S, credits near the end to the end", async () => {
    const { view, video, st } = withSegments();
    await flush();
    await playTo(video, st, 580);
    view.getByRole("button", { name: "Skip Credits" });
    await press("s");
    expect(st.currentTime).toBe(600);
  });

  it("skips by itself under the profile's auto, and shows nothing under off", async () => {
    const { view, video, st } = withSegments({ introSkip: "auto", creditsSkip: "off" });
    await flush();
    await playTo(video, st, 12);
    expect(st.currentTime).toBe(60);
    await playTo(video, st, 580);
    expect(view.queryByRole("button", { name: "Skip Credits" })).toBeNull();
    await press("s");
    expect(st.currentTime).toBe(580);
  });
});
