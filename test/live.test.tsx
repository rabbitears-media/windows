// The server's live events, followed while a profile browses, as the changes
// the screens read again.
import type { LiveEvent } from "@rabbit-ears/core/live";
import { act, renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { Change } from "../src/shared/app/model";
import { useLive } from "../src/shared/ui/live";
import { ModelProvider } from "../src/shared/ui/model-context";
import { browsing, json, type Call } from "./support";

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

  it("asks nothing while hidden, and has every screen read all it shows again on return", async () => {
    const { heard, to } = await follow([]);
    await waitFor(() => expect(to("/events")).toHaveLength(2));
    visibility("hidden");
    // The poll held when it went is dropped.
    await act(() => new Promise((r) => setTimeout(r, 10)));
    expect(heard).toEqual([]);
    expect(to("/events")).toHaveLength(2);
    visibility("visible");
    expect(heard).toEqual([[]]);
    await waitFor(() => expect(to("/events")).toHaveLength(4));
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
