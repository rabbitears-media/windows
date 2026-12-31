// The server's live events, followed while a profile browses, as the changes
// the screens read again.
import type { LiveEvent } from "@rabbit-ears/core/live";
import { act, renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { Change } from "../src/shared/app/model";
import { useLive } from "../src/shared/ui/live";
import { ModelProvider } from "../src/shared/ui/model-context";
import { ShownContext, useChanges } from "../src/shared/ui/shown";
import { PROFILE, browsing, json, type Call } from "./support";

const ITEM = "0190a000-0000-7000-8000-0000000000a1";
const COLLECTION = "0190a000-0000-7000-8000-0000000000c1";
const SESSION = "0190a000-0000-7000-8000-0000000000d1";

/** A server that starts the stream at cursor 0 and answers batches in turn, then holds. */
function stream(batches: LiveEvent[][]) {
  return (c: Call) => {
    if (!c.query.has("after")) return { cursor: "0", resync: false, events: [] };
    const n = Number(c.query.get("after"));
    if (n >= batches.length) return new Promise(() => {});
    return { cursor: String(n + 1), resync: false, events: batches[n] };
  };
}

async function follow(batches: LiveEvent[][], routes: Record<string, () => unknown> = {}) {
  const s = await browsing({ "GET /events": stream(batches), ...routes });
  const heard: Change[][] = [];
  s.model.onChange((changes) => heard.push(changes));
  const view = renderHook(() => useLive(), {
    wrapper: ({ children }: { children: ReactNode }) => (
      <ModelProvider model={s.model}>{children}</ModelProvider>
    ),
  });
  return { ...s, heard, view };
}

const visibility = (state: DocumentVisibilityState) => {
  vi.spyOn(document, "visibilityState", "get").mockReturnValue(state);
  act(() => void document.dispatchEvent(new Event("visibilitychange")));
};

afterEach(() => vi.restoreAllMocks());

describe("useLive", () => {
  it("tells the screens of each title a watch event names, and a collection's progress", async () => {
    const { heard } = await follow([
      [
        { kind: "watch_state", itemId: ITEM },
        { kind: "progress", collectionId: COLLECTION },
        { kind: "station" },
      ],
    ]);
    await waitFor(() => expect(heard).toEqual([[{ id: ITEM }, { id: COLLECTION }]]));
  });

  it("tells the end of another device's play, but not its start, which changes no watch state", async () => {
    const OTHER = "0190a000-0000-7000-8000-0000000000a2";
    const { heard } = await follow([
      [{ kind: "playback", change: "ended", itemId: ITEM, sessionId: SESSION }],
      [{ kind: "playback", change: "started", itemId: ITEM, sessionId: SESSION }],
      [{ kind: "watch_state", itemId: OTHER }],
    ]);
    await waitFor(() => expect(heard).toEqual([[{ id: ITEM, ended: SESSION }], [{ id: OTHER }]]));
  });

  it("tells a player of its session's end, with a library's scan too", async () => {
    const ended = { kind: "playback", change: "ended", itemId: ITEM, sessionId: SESSION } as const;
    const { heard } = await follow([[{ kind: "library" }, ended]]);
    await waitFor(() => expect(heard).toEqual([[], [{ id: ITEM, ended: SESSION }]]));
  });

  it("has every screen read all it shows again after a library's scan", async () => {
    const { heard } = await follow([[{ kind: "watch_state", itemId: ITEM }, { kind: "library" }]]);
    await waitFor(() => expect(heard).toEqual([[]]));
  });

  it("tells a player of its session another device took with Move here, with a library's scan too", async () => {
    const moved = { kind: "playback", change: "moved", itemId: ITEM, sessionId: SESSION } as const;
    const { heard } = await follow([[moved], [{ kind: "library" }, moved]]);
    await waitFor(() =>
      expect(heard).toEqual([[{ id: ITEM, moved: SESSION }], [], [{ id: ITEM, moved: SESSION }]]),
    );
  });

  it("reads the household again on a household event, the active profile taking its new preferences", async () => {
    const avery = {
      id: PROFILE,
      name: "Avery",
      hasPin: false,
      autoplay: false,
      skipForwardSeconds: 30,
    };
    const ren = { id: "0190a000-0000-7000-8000-00000000000b", name: "Ren", hasPin: false };
    const { model, heard, to } = await follow([[{ kind: "household" }]], {
      "GET /me": () => ({ activeProfileId: PROFILE, profiles: [avery, ren] }),
    });
    await waitFor(() =>
      expect(model.profile).toMatchObject({ autoplay: false, skipForwardSeconds: 30 }),
    );
    expect(to("/me")).toHaveLength(1);
    expect(model.profiles.map((p) => p.name)).toEqual(["Avery", "Ren"]);
    expect(heard).toEqual([]);
  });

  it("keeps browsing as the profile was when the household read again fails or lacks it", async () => {
    const other = { id: "0190a000-0000-7000-8000-00000000000b", name: "Ren", hasPin: false };
    const answers = [
      json({ message: "boom" }, 503),
      { account: { name: "Avery" }, profiles: [other] },
    ];
    const { model, to } = await follow([[{ kind: "household" }], [{ kind: "household" }]], {
      "GET /me": () => answers.shift(),
    });
    await waitFor(() => expect(to("/me")).toHaveLength(2));
    await waitFor(() => expect(model.profiles.map((p) => p.name)).toEqual(["Ren"]));
    expect(model.reporter.recent[0]?.context).toBe("live.me");
    expect(model.phase.kind).toBe("browsing");
    expect(model.profile).toMatchObject({ id: PROFILE, name: "Avery" });
    expect(model.notice).toBeUndefined();
  });

  it("asks nothing while hidden, and follows on from its cursor on return", async () => {
    const { heard, to } = await follow([]);
    await waitFor(() => expect(to("/events")).toHaveLength(2));
    visibility("hidden");
    // The poll held when it went is dropped.
    await act(() => new Promise((r) => setTimeout(r, 10)));
    expect(heard).toEqual([]);
    expect(to("/events")).toHaveLength(2);
    expect(to("/me")).toHaveLength(0);
    visibility("visible");
    await waitFor(() => expect(to("/events")).toHaveLength(3));
    // What happened while hidden comes from the cursor; nothing is read all again.
    expect(to("/events")[2]?.query.get("after")).toBe("0");
    expect(heard).toEqual([]);
    expect(to("/me")).toHaveLength(0);
  });

  it("has every screen, and so a player, read all it shows again on a resync", async () => {
    const answers = [
      { cursor: "0", resync: false, events: [] },
      { cursor: "9", resync: true, events: [] },
    ];
    const { heard } = await follow([], {
      "GET /events": () => answers.shift() ?? new Promise(() => {}),
    });
    await waitFor(() => expect(heard).toEqual([[]]));
  });

  it("signs out once the server no longer knows the device", async () => {
    const gone = () => json({ code: "unauthorized", message: "sign in required" }, 401);
    const { model } = await follow([], { "GET /events": gone, "GET /me": gone });
    await waitFor(() => expect(model.phase.kind).toBe("server"));
  });

  it("stays signed in on a proxy's 401 to the stream", async () => {
    const { model, to } = await follow([], {
      "GET /events": () => new Response("no", { status: 401 }),
      "GET /me": () => ({ profiles: [] }),
    });
    await waitFor(() => expect(to("/me")).toHaveLength(1));
    expect(model.phase.kind).toBe("browsing");
  });

  it("stops asking once unmounted", async () => {
    const { view, to } = await follow([]);
    await waitFor(() => expect(to("/events")).toHaveLength(2));
    view.unmount();
    visibility("hidden");
    visibility("visible");
    await new Promise((r) => setTimeout(r, 50));
    expect(to("/events")).toHaveLength(2);
  });
});

describe("useChanges with changes that may be any show's", () => {
  // "ep…" names an episode without its show; "held" a title the screen holds.
  const anyShow = (c: Change) => !c.showId && c.id !== "held";

  async function screen() {
    const { model } = await browsing({});
    vi.useFakeTimers();
    let shown = true;
    const apply = vi.fn<(changes: Change[]) => void>();
    const view = renderHook(() => useChanges(apply, anyShow), {
      wrapper: ({ children }: { children: ReactNode }) => (
        <ModelProvider model={model}>
          <ShownContext.Provider value={shown}>{children}</ShownContext.Provider>
        </ModelProvider>
      ),
    });
    const show = (on: boolean) => ((shown = on), view.rerender());
    const announce = (...changes: Change[]) => act(() => model.announce(...changes));
    return { apply, show, announce, view };
  }

  afterEach(() => vi.useRealTimers());

  it("applies them at most once a minute while shown, the burst held at once when the minute ends", async () => {
    const { apply, announce } = await screen();
    // The screen read all it shows as it mounted.
    announce({ id: "ep1" });
    announce({ id: "held" }, { id: "ep2", showId: "a-show" });
    expect(apply.mock.calls).toEqual([[[{ id: "held" }, { id: "ep2", showId: "a-show" }]]]);
    announce({ id: "ep3" });
    act(() => vi.advanceTimersByTime(60_000));
    expect(apply.mock.calls.slice(1)).toEqual([[[{ id: "ep1" }, { id: "ep3" }]]]);

    announce({ id: "ep4" });
    act(() => vi.advanceTimersByTime(59_999));
    expect(apply).toHaveBeenCalledTimes(2);
    act(() => vi.advanceTimersByTime(1));
    expect(apply.mock.calls.slice(2)).toEqual([[[{ id: "ep4" }]]]);

    act(() => vi.advanceTimersByTime(60_000));
    announce({ id: "ep5" });
    expect(apply.mock.calls.slice(3)).toEqual([[[{ id: "ep5" }]]]);
  });

  it("applies them at once on showing again, and leaves those waiting to an empty batch", async () => {
    const { apply, announce, show } = await screen();
    show(false);
    announce({ id: "ep1" });
    expect(apply).not.toHaveBeenCalled();
    show(true);
    expect(apply.mock.calls).toEqual([[[{ id: "ep1" }]]]);

    announce({ id: "ep2" });
    announce();
    expect(apply.mock.calls.slice(1)).toEqual([[[]]]);
    act(() => vi.advanceTimersByTime(120_000));
    expect(apply).toHaveBeenCalledTimes(2);
  });

  it("waits for nothing once unmounted", async () => {
    const { apply, announce, view } = await screen();
    announce({ id: "ep1" });
    view.unmount();
    act(() => vi.advanceTimersByTime(60_000));
    expect(apply).not.toHaveBeenCalled();
    expect(vi.getTimerCount()).toBe(0);
  });
});
