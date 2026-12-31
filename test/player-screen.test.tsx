import { SpatialNavigation, setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { act, cleanup, render, screen } from "@testing-library/react";
import { useSyncExternalStore } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { AppModel, Change } from "../src/shared/app/model";
import { Button, FocusGroup, startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { NavProvider, dispatch, useCommand, type Nav } from "../src/xbox/nav";
import { PlayerScreen } from "../src/xbox/screens/player";
import { fakeServer, json, type Answer, type Call } from "./support";

const BASE = "http://192.168.1.20:8096";
const SESSION = "0190a000-0000-7000-8000-000000000007";
const ITEM = "0190a000-0000-7000-8000-000000000005";
const PROFILE = "0190a000-0000-7000-8000-000000000002";

/** The Shell's notice: its OK takes focus as it shows. */
function NoticeProbe({ model }: { model: AppModel }) {
  const text = useSyncExternalStore(model.subscribe.bind(model), () => model.notice);
  return text ? (
    <FocusGroup focusKey="shell-notice" autoFocus boundary>
      <Button title="OK" onPress={() => model.tell(undefined)} />
    </FocusGroup>
  ) : null;
}

function world(
  params: Record<string, string>,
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
          positionMs: 60_000,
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
  const watchers = new Set<() => void>();
  const model = {
    api,
    base: BASE,
    profile: active,
    viewer: { api, profile: active },
    phase: { kind: "browsing" },
    me: undefined,
    notice: undefined as string | undefined,
    subscribe: (l: () => void) => (watchers.add(l), () => watchers.delete(l)),
    fetch: vi.fn(async () => new Response("WEBVTT")),
    fail: vi.fn(),
    announce: vi.fn(),
    tell: vi.fn(),
    onChange: (l: (changes: Change[]) => void) => (heard.add(l), () => heard.delete(l)),
  } as unknown as AppModel;
  const nav: Nav = { push: vi.fn(), pop: vi.fn(), tab: vi.fn() };
  const view = render(
    <ModelProvider model={model}>
      <NavProvider nav={nav}>
        <PlayerScreen params={params} />
        <NoticeProbe model={model} />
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
  const announce = (...changes: Change[]) => heard.forEach((l) => l(changes));
  const say = (text: string | undefined) =>
    act(async () => {
      model.notice = text;
      watchers.forEach((l) => l());
    });
  return { calls, nav, video, st, view, model, announce, say };
}

const flush = () => act(() => vi.advanceTimersByTimeAsync(10));
const press = async (keyCode: number) => {
  await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode })));
  await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode })));
  await act(() => vi.advanceTimersByTimeAsync(200));
};

// The focus library keeps one key throttle for the file, timed by Date: each test's clock starts
// past where the last one stopped, or its first press could be dropped as too soon after the
// last test's.
let stopped = 0;
beforeEach(() => {
  vi.useFakeTimers({
    toFake: ["setTimeout", "clearTimeout", "setInterval", "clearInterval", "Date"],
    now: Math.max(Date.now(), stopped + 1000),
  });
  startFocus();
});
afterEach(() => {
  stopped = Date.now();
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

  it("tells the server of a display change while playing, through the page's own events, until it closes", async () => {
    const DISPLAY = `PUT /playback/sessions/${SESSION}/display`;
    const { calls, view } = world(
      { id: ITEM },
      {
        [DISPLAY]: () =>
          json({
            action: "continue",
            stream: { sessionId: SESSION, streamUrl: "/api/v2/streams/k/0/file", sidecars: [] },
          }),
      },
    );
    await flush();
    vi.stubGlobal("screen", { width: 3840, height: 2160 });
    act(() => void window.dispatchEvent(new Event("resize")));
    await flush();
    expect(calls.find((c) => c.key === DISPLAY)?.body).toMatchObject({ width: 3840, height: 2160 });
    view.unmount();
    await flush();
    act(() => void window.dispatchEvent(new Event("resize")));
    await flush();
    expect(calls.filter((c) => c.key === DISPLAY)).toHaveLength(1);
    vi.unstubAllGlobals();
  });

  it("starts from the beginning when the route says 0", async () => {
    const { calls } = world({ id: ITEM, positionMs: "0" });
    await flush();
    expect(calls.find((c) => c.key === "POST /playback/sessions")!.body).toMatchObject({
      positionMs: 0,
    });
  });

  it("starts a playlist's row in the playlist, and a collection's movie in the collection", async () => {
    const inPlaylist = world({ id: ITEM, playlist: "p", index: "3" });
    await flush();
    expect(inPlaylist.calls.find((c) => c.key === "POST /playback/sessions")!.body).toMatchObject({
      itemId: ITEM,
      playlistId: "p",
      index: 3,
    });
    cleanup();
    const inCollection = world({ id: ITEM, collection: "c", edition: "e" });
    await flush();
    const body = inCollection.calls.find((c) => c.key === "POST /playback/sessions")!.body;
    expect(body).toMatchObject({ itemId: ITEM, collectionId: "c", editionId: "e" });
    expect(body).not.toHaveProperty("index");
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

  it("redraws only the seek bar as the video plays, handing no control new handlers", async () => {
    const { view, video, st } = world({ id: ITEM });
    await flush();
    const updates = vi.spyOn(SpatialNavigation, "updateFocusable");
    for (const s of [90, 91, 92]) {
      st.currentTime = s;
      await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    }
    expect(view.getByText("1:32")).toBeTruthy();
    expect(updates).not.toHaveBeenCalled();
    updates.mockRestore();
  });

  it("leaves the seek bar undrawn while the controls are hidden, showing the time reached as they come back", async () => {
    const { view, video, st } = world({ id: ITEM });
    await flush();
    await act(async () => void video.dispatchEvent(new Event("playing")));
    await act(() => vi.advanceTimersByTimeAsync(5100));
    const overlay = view.container.querySelector(".player-overlay")!;
    expect(overlay.classList).toContain("hidden");
    st.currentTime = 90;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    expect(view.queryByText("1:30")).toBeNull();
    await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode: 38 })));
    expect(overlay.classList).not.toContain("hidden");
    expect(view.getByText("1:30")).toBeTruthy();
  });

  it("leaves focus on a notice's OK as the controls hide, so A dismisses it", async () => {
    const { view, video, st, say } = world({ id: ITEM });
    await flush();
    await act(async () => void video.dispatchEvent(new Event("playing")));
    await say("Couldn’t change subtitles.");
    expect(view.getByRole("button", { name: "OK" }).classList).toContain("focused");
    await act(() => vi.advanceTimersByTimeAsync(6000));
    expect(view.getByRole("button", { name: "OK" }).classList).toContain("focused");
    await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode: 13 })));
    await flush();
    expect(st.paused).toBe(false);
  });

  it("leaves focus on a notice's OK as playback fails, until it goes", async () => {
    let refuse = (): void => {};
    const refused = new Promise<void>((r) => (refuse = r));
    const { view, say } = world(
      { id: ITEM },
      {
        "POST /playback/sessions": async () => {
          await refused;
          return json({ code: "unavailable" }, 503);
        },
      },
    );
    await say("Couldn’t change subtitles.");
    refuse();
    await flush();
    expect(view.getByRole("alert")).toBeTruthy();
    expect(view.getByRole("button", { name: "OK" }).classList).toContain("focused");
    await say(undefined);
    expect(view.getByRole("button", { name: "Back" }).classList).toContain("focused");
  });

  it("takes the bar once per title, not again as a later notice goes", async () => {
    const { view, video, say } = world({ id: ITEM });
    await flush();
    await act(async () => void video.dispatchEvent(new Event("playing")));
    await act(async () => void setFocus("player-subtitles"));
    await say("Couldn’t change subtitles.");
    await say(undefined);
    expect(view.getByRole("slider").classList).not.toContain("focused");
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

  it("marks the chosen subtitle row as pressed, for Narrator", async () => {
    const { view } = world({ id: ITEM });
    await flush();
    const press = async (keyCode: number) => {
      await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode })));
      await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode })));
      await act(() => vi.advanceTimersByTimeAsync(200));
    };
    await press(38);
    await press(13);
    expect(view.getByRole("button", { name: "Off", pressed: false })).toBeTruthy();
    expect(view.getByRole("button", { name: "Only for non-English", pressed: true })).toBeTruthy();
  });

  it("says so and keeps the subtitles before when the server refuses a pick", async () => {
    const { view, model } = world(
      { id: ITEM },
      { [`PUT /playback/sessions/${SESSION}/tracks`]: () => json({ code: "unavailable" }, 503) },
    );
    await flush();
    const press = async (keyCode: number) => {
      await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode })));
      await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode })));
      await act(() => vi.advanceTimersByTimeAsync(200));
    };
    await press(38);
    await press(13);
    await press(38);
    await press(13);
    await flush();
    expect(model.fail).toHaveBeenCalledWith(
      "player.tracks",
      expect.anything(),
      "Couldn’t change subtitles.",
    );
    await press(13);
    expect(view.getByRole("button", { name: "Only for non-English", pressed: true })).toBeTruthy();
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
    const press = async (keyCode: number) => {
      await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode })));
      await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode })));
      await act(() => vi.advanceTimersByTimeAsync(200));
    };
    await press(38);
    await press(13);
    const text = view.container.textContent ?? "";
    expect(text).toContain("English SDH");
    expect(text).toContain("English Commentary");
    expect(text).not.toContain("English English");
  });

  it("Back on a pending position leaves a paused video paused", async () => {
    const { video, st, nav } = world({ id: ITEM });
    await flush();
    await act(async () => void video.pause());
    st.currentTime = 200;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    await act(async () => void dispatch("forward"));
    await act(async () => void dispatch("back"));
    expect(nav.pop).not.toHaveBeenCalled();
    expect(st.paused).toBe(true);
    expect(st.currentTime).toBe(200);
  });

  it("Back cancels a pending position, then ends the session where it is and closes", async () => {
    const { video, st, calls, nav, model } = world({ id: ITEM });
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
      params: { positionMs: "201000" },
    });
    expect(model.announce).toHaveBeenCalledExactlyOnceWith({ id: ITEM });
  });

  it.each([
    ["the subtitle menu is open", async () => (await press(38), await press(13))],
    ["a position is pending", async () => act(async () => void dispatch("rewind"))],
  ])("Back on the failed card closes at once when %s", async (_, open) => {
    const { video, st, nav, view } = world(
      { id: ITEM },
      { [`POST /playback/sessions/${SESSION}/events`]: () => json({ code: "conflict" }, 409) },
    );
    await flush();
    st.currentTime = 100;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    await open();
    Object.defineProperty(video, "error", { value: { code: 4, message: "unsupported" } });
    await act(async () => void video.dispatchEvent(new Event("error")));
    await flush();
    expect(view.getByRole("alert")).toBeTruthy();
    expect(view.getByRole("button", { name: "Back" }).classList).toContain("focused");
    await act(async () => void dispatch("back"));
    await flush();
    expect(nav.pop).toHaveBeenCalledOnce();
  });

  it.each([
    ["Subtitles", "player-subtitles"],
    ["Next", "player-next"],
  ])(
    "Back on the %s button returns focus to the bar; Back on the bar then closes",
    async (name, key) => {
      const UP_NEXT = `GET /profiles/${PROFILE}/up-next/${ITEM}`;
      const { view, nav } = world(
        { id: ITEM },
        { [UP_NEXT]: () => json({ itemId: ITEM, kind: "movie", title: "Next one" }) },
      );
      await flush();
      await act(async () => void setFocus(key));
      expect(view.getByRole("button", { name }).classList).toContain("focused");
      await act(async () => void dispatch("back"));
      await flush();
      expect(nav.pop).not.toHaveBeenCalled();
      expect(view.getByRole("slider").classList).toContain("focused");
      await act(async () => void dispatch("back"));
      await flush();
      expect(nav.pop).toHaveBeenCalledOnce();
    },
  );

  it("closes and tells where it went when another device takes the session with Move here", async () => {
    const { announce, calls, nav, model } = world(
      { id: ITEM },
      { [`GET /playback/sessions/${SESSION}`]: { id: SESSION, movedToDeviceName: "Living Room" } },
    );
    await flush();
    act(() => announce({ id: ITEM, moved: SESSION }));
    await flush();
    expect(nav.pop).toHaveBeenCalledOnce();
    expect(model.tell).toHaveBeenCalledExactlyOnceWith("Moved to Living Room");
    expect(calls.map((c) => c.key)).toContain(`DELETE /playback/sessions/${SESSION}`);
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("closes and tells where it went when the session moved while its end went unheard", async () => {
    const { announce, nav, model } = world(
      { id: ITEM },
      { [`GET /playback/sessions/${SESSION}`]: { id: SESSION, movedToDeviceName: "Living Room" } },
    );
    await flush();
    act(() => announce());
    await flush();
    expect(nav.pop).toHaveBeenCalledOnce();
    expect(model.tell).toHaveBeenCalledExactlyOnceWith("Moved to Living Room");
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("closes and tells why when the server's admin stops the session", async () => {
    const { announce, calls, nav, model } = world(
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
    expect(nav.pop).toHaveBeenCalledOnce();
    expect(model.tell).toHaveBeenCalledExactlyOnceWith(
      "Stopped by the server’s admin: Maintenance",
    );
    expect(calls.map((c) => c.key)).toContain(`DELETE /playback/sessions/${SESSION}`);
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("keeps Y from the Shell, which would close the player for Search", async () => {
    const search = vi.fn();
    function Shell() {
      useCommand("search", search);
      return null;
    }
    render(<Shell />);
    const { calls, nav } = world({ id: ITEM });
    await flush();
    await act(async () => void dispatch("search"));
    await flush();
    expect(search).not.toHaveBeenCalled();
    expect(nav.pop).not.toHaveBeenCalled();
    expect(calls.some((c) => c.key.startsWith("DELETE"))).toBe(false);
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
      expect(view.getByRole("dialog", { name: "Next up" })).toBeTruthy();
      expect(view.getByText("Plays in 10s")).toBeTruthy();
      await act(() => vi.advanceTimersByTimeAsync(9000));
      expect(view.getByText("Plays in 1s")).toBeTruthy();
      expect(starts(calls)).toHaveLength(1);
      await act(() => vi.advanceTimersByTimeAsync(1000));
      await flush();
      expect(starts(calls).at(-1)).toMatchObject({ itemId: NEXT, positionMs: 0 });
      expect(view.queryByText(/Next up/)).toBeNull();
      expect(nav.pop).not.toHaveBeenCalled();
    });

    it("holds the countdown while the app is out of sight, playing on once it is back", async () => {
      const { video, calls, view } = world({ id: ITEM }, next);
      await end(video);
      const seen = vi.spyOn(document, "visibilityState", "get").mockReturnValue("hidden");
      await act(() => vi.advanceTimersByTimeAsync(30_000));
      await flush();
      expect(view.getByText("Plays in 10s")).toBeTruthy();
      expect(starts(calls)).toHaveLength(1);
      seen.mockReturnValue("visible");
      await act(() => vi.advanceTimersByTimeAsync(10_000));
      await flush();
      expect(starts(calls).at(-1)).toMatchObject({ itemId: NEXT });
      seen.mockRestore();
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

    it("waits for Play with the profile's autoplay off, and saves it turned on", async () => {
      const { video, calls, view, model } = world(
        { id: ITEM },
        {
          ...next,
          [`PUT /profiles/${PROFILE}/preferences`]: () => json({ autoplay: true }),
        },
        { autoplay: false },
      );
      await end(video);
      expect(view.queryByText(/Plays in/)).toBeNull();
      await act(() => vi.advanceTimersByTimeAsync(20_000));
      expect(starts(calls)).toHaveLength(1);
      await act(async () => void view.getByText("Autoplay: Off").click());
      await flush();
      expect(calls.find((c) => c.key.endsWith("/preferences"))?.body).toEqual({ autoplay: true });
      expect(model.profile?.autoplay).toBe(true);
      expect(view.getByText("Plays in 10s")).toBeTruthy();
      await act(async () => void dispatch("play"));
      await flush();
      expect(starts(calls).at(-1)).toMatchObject({ itemId: NEXT });
    });

    it("Back on the card closes the player", async () => {
      const { video, calls, nav } = world({ id: ITEM }, next);
      await end(video);
      await act(async () => void dispatch("back"));
      await flush();
      expect(nav.pop).toHaveBeenCalledOnce();
      expect(starts(calls)).toHaveLength(1);
    });

    it("leaves focus on a notice's OK as the card shows, until it goes", async () => {
      const { video, view, say } = world({ id: ITEM }, next);
      await flush();
      await say("Couldn’t save Autoplay.");
      await end(video);
      expect(view.getByRole("button", { name: "OK" }).classList).toContain("focused");
      await say(undefined);
      expect(view.getByRole("button", { name: "Play now" }).classList).toContain("focused");
    });

    it("leaves focus on a notice's OK as the next title attaches, until it goes", async () => {
      const { video, view, say } = world({ id: ITEM }, next);
      await end(video);
      await say("Couldn’t save Autoplay.");
      await act(async () => void dispatch("play"));
      await flush();
      expect(view.getByRole("button", { name: "OK" }).classList).toContain("focused");
      await say(undefined);
      expect(view.getByRole("slider").classList).toContain("focused");
    });

    it("opens the next title with no subtitle menu left over, its controls hiding as usual", async () => {
      const { video, view } = world({ id: ITEM }, next);
      await flush();
      await press(38);
      await press(13);
      expect(view.getByRole("button", { name: "Only for non-English" })).toBeTruthy();
      await act(async () => void video.dispatchEvent(new Event("ended")));
      await flush();
      await act(async () => void dispatch("play"));
      await flush();
      expect(view.queryByRole("button", { name: "Only for non-English" })).toBeNull();
      await act(() => vi.advanceTimersByTimeAsync(20_000));
      expect(view.container.querySelector(".player-overlay")?.classList).toContain("hidden");
    });

    it("asks nothing for a play alone, and closes", async () => {
      const { video, calls, nav } = world({ id: ITEM, alone: "1" }, next);
      await end(video);
      expect(nav.pop).toHaveBeenCalledOnce();
      expect(calls.some((c) => c.key === UP_NEXT)).toBe(false);
    });
  });
});

describe("PlayerScreen's Next button", () => {
  const NEXT = "0190a000-0000-7000-8000-00000000000a";
  const UP_NEXT = `GET /profiles/${PROFILE}/up-next/${ITEM}`;
  const next = {
    [UP_NEXT]: () => json({ itemId: NEXT, kind: "movie", title: "Next one" }),
    [`GET /items/${NEXT}`]: () => json({ id: NEXT, kind: "movie", parsedTitle: "Next one" }),
  };
  const starts = (calls: Call[]) =>
    calls.filter((c) => c.key === "POST /playback/sessions").map((c) => c.body);

  it("shows while a title follows, and plays it from its start, ending this one where it is", async () => {
    const { view, calls, video, st } = world({ id: ITEM }, next);
    await flush();
    st.currentTime = 90;
    await act(async () => void video.dispatchEvent(new Event("timeupdate")));
    await act(async () => void view.getByRole("button", { name: "Next" }).click());
    await flush();
    expect(calls.find((c) => c.key === `DELETE /playback/sessions/${SESSION}`)?.params).toEqual({
      positionMs: "90000",
    });
    expect(starts(calls).at(-1)).toMatchObject({ itemId: NEXT, positionMs: 0 });
    expect(starts(calls)).toHaveLength(2);
  });

  it("takes focus from the D-pad, and focus returns to the bar as the next title plays", async () => {
    const { view } = world({ id: ITEM }, next);
    await flush();
    const button = view.getByRole("button", { name: "Next" });
    await act(async () => void setFocus("player-next"));
    expect(button.classList).toContain("focused");
    await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode: 13 })));
    await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode: 13 })));
    await flush();
    expect(view.getByRole("slider").classList).toContain("focused");
  });

  it("is absent with nothing following, and for a play alone", async () => {
    const none = world({ id: ITEM });
    await flush();
    expect(none.view.queryByRole("button", { name: "Next" })).toBeNull();
    cleanup();
    const alone = world({ id: ITEM, alone: "1" }, next);
    await flush();
    expect(alone.view.queryByRole("button", { name: "Next" })).toBeNull();
  });
});

describe("PlayerScreen's Skip Intro and Skip Credits", () => {
  const FILE = "GET /media-files/0190a000-0000-7000-8000-000000000009";
  const INTRO = { id: "i", kind: "intro", startMs: 70_000, endMs: 120_000, source: "audio" };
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
  const press = async (keyCode: number) => {
    await act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { keyCode })));
    await act(async () => void window.dispatchEvent(new KeyboardEvent("keyup", { keyCode })));
    await act(() => vi.advanceTimersByTimeAsync(200));
  };
  const focused = (view: ReturnType<typeof world>["view"]) =>
    view.container.querySelector(".focused");

  it("focuses Skip Intro as it shows, so A skips the intro; focus then returns to the bar", async () => {
    const { view, video, st } = withSegments();
    await flush();
    await playTo(video, st, 65);
    expect(view.queryByRole("button", { name: "Skip Intro" })).toBeNull();
    await playTo(video, st, 71);
    const skip = view.getByRole("button", { name: "Skip Intro" });
    expect(focused(view)).toBe(skip);
    await press(195);
    expect(st.currentTime).toBe(120);
    expect(st.paused).toBe(false);
    await playTo(video, st, 120);
    expect(view.queryByRole("button", { name: "Skip Intro" })).toBeNull();
    expect(focused(view)?.getAttribute("aria-label")).toBe("Position");
  });

  it("takes Back on Skip Intro to the bar, leaving the player open", async () => {
    const { view, video, st, nav } = withSegments();
    await flush();
    await playTo(video, st, 71);
    expect(focused(view)).toBe(view.getByRole("button", { name: "Skip Intro" }));
    await act(async () => void dispatch("back"));
    await flush();
    expect(nav.pop).not.toHaveBeenCalled();
    expect(focused(view)?.getAttribute("aria-label")).toBe("Position");
  });

  it("keeps Skip focused once the controls hide, and Left still skips back from it", async () => {
    const { view, video, st } = withSegments();
    await flush();
    await playTo(video, st, 80);
    await act(() => vi.advanceTimersByTimeAsync(6000));
    expect(focused(view)).toBe(view.getByRole("button", { name: "Skip Intro" }));
    await press(205);
    expect(st.paused).toBe(true);
    expect(view.queryByRole("button", { name: "Skip Intro" })).toBeNull();
    expect(focused(view)?.getAttribute("aria-label")).toBe("Position");
    await press(195);
    expect(st.currentTime).toBe(65);
  });

  it("leaves focus on a notice's OK as a segment starts, until it goes", async () => {
    const { view, video, st, say } = withSegments();
    await flush();
    await say("Couldn’t change subtitles.");
    await playTo(video, st, 80);
    expect(view.getByRole("button", { name: "OK" }).classList).toContain("focused");
    await say(undefined);
    expect(focused(view)).toBe(view.getByRole("button", { name: "Skip Intro" }));
  });

  it("moves between Skip and the bar with Up and Down", async () => {
    const { view, video, st } = withSegments();
    await flush();
    await playTo(video, st, 80);
    await press(203);
    expect(focused(view)?.getAttribute("aria-label")).toBe("Position");
    await press(204);
    expect(focused(view)).toBe(view.getByRole("button", { name: "Skip Intro" }));
  });

  it("skips credits that run to the end to the end with A", async () => {
    const { view, video, st } = withSegments();
    await flush();
    await playTo(video, st, 575);
    expect(focused(view)).toBe(view.getByRole("button", { name: "Skip Credits" }));
    await press(13);
    expect(st.currentTime).toBe(600);
  });

  it("skips by itself under the profile's auto, and shows nothing under off", async () => {
    const { view, video, st } = withSegments({ introSkip: "auto", creditsSkip: "off" });
    await flush();
    await playTo(video, st, 71);
    expect(st.currentTime).toBe(120);
    await playTo(video, st, 575);
    expect(view.queryByRole("button", { name: "Skip Credits" })).toBeNull();
  });
});
