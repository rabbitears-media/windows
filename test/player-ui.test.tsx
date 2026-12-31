import { createApi } from "@rabbit-ears/core";
import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { AppModel } from "../src/shared/app/model";
import type { PlayerController } from "../src/shared/player/controller";
import {
  COUNTDOWN_S,
  controllerOptions,
  useAutoplay,
  useCountdown,
  useRolling,
} from "../src/shared/ui/player";

const BASE = "http://192.168.1.20:8477";
const PROFILE = "0190a000-0000-7000-8000-000000000002";

function fakeModel(answer = () => new Response(JSON.stringify({ autoplay: false }))) {
  const sent: unknown[] = [];
  const api = createApi({
    baseUrl: BASE + "/api/v2",
    fetch: async (req) => {
      sent.push(await req.json());
      return answer();
    },
  });
  const profile = { id: PROFILE, autoplay: true as boolean | undefined };
  const listeners = new Set<() => void>();
  const model = {
    subscribe: (l: () => void) => (listeners.add(l), () => listeners.delete(l)),
    api,
    base: BASE,
    profile,
    viewer: { api, profile },
    fetch: vi.fn(async () => new Response("WEBVTT")),
    fail: vi.fn(),
    announce: vi.fn(),
  } as unknown as AppModel;
  // As the model tells of a Me read again.
  const tell = () => listeners.forEach((l) => l());
  return { model, sent, profile, tell };
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "setInterval", "clearInterval"] });
});
afterEach(() => vi.useRealTimers());

describe("controllerOptions", () => {
  it("plays what the route names, for the active profile", () => {
    const { model } = fakeModel();
    const o = controllerOptions(
      model,
      {
        id: "i",
        positionMs: "1500",
        edition: "e",
        audio: "a",
        playlist: "p",
        index: "3",
        collection: "c",
      },
      true,
    );
    expect(o).toMatchObject({
      base: BASE,
      profileId: PROFILE,
      itemId: "i",
      positionMs: 1500,
      editionId: "e",
      audioTrackId: "a",
      playlistId: "p",
      index: 3,
      collectionId: "c",
      xbox: true,
      askNext: true,
    });
    expect(controllerOptions(model, { id: "i", alone: "1" }, false)).toMatchObject({
      xbox: false,
      askNext: false,
    });
  });

  it("starts from 0 when told, and leaves a missing, negative or unreadable start to the server", () => {
    const { model } = fakeModel();
    const at = (positionMs?: string) =>
      controllerOptions(
        model,
        positionMs === undefined ? { id: "i" } : { id: "i", positionMs },
        false,
      ).positionMs;
    expect(at("0")).toBe(0);
    expect(at()).toBeUndefined();
    expect(at("-1")).toBeUndefined();
    expect(at("abc")).toBeUndefined();
    expect(at("Infinity")).toBeUndefined();
    expect(controllerOptions(model, { id: "i", index: "x" }, false).index).toBeUndefined();
  });

  it("reads subtitles through the device's fetch, failing on an error answer", async () => {
    const { model } = fakeModel();
    const o = controllerOptions(model, { id: "i" }, false);
    expect(await o.fetchText(`${BASE}/s.vtt`)).toBe("WEBVTT");
    vi.mocked(model.fetch).mockResolvedValueOnce(new Response("", { status: 403 }));
    await expect(o.fetchText(`${BASE}/s.vtt`)).rejects.toThrow("Subtitles answered 403");
  });

  it("reports through the model, names what played, and reads the profile's skip modes as it plays", () => {
    const { model, profile } = fakeModel();
    const o = controllerOptions(model, { id: "i" }, false);
    const e = new Error("x");
    o.report("player.start", e);
    expect(model.fail).toHaveBeenCalledWith("player.start", e, undefined);
    o.report("player.tracks", e, "Couldn’t change subtitles.");
    expect(model.fail).toHaveBeenCalledWith("player.tracks", e, "Couldn’t change subtitles.");
    o.played?.({ id: "i" });
    expect(model.announce).toHaveBeenCalledWith({ id: "i" });
    Object.assign(profile, { introSkip: "auto" });
    expect(o.skipModes?.()).toMatchObject({ introSkip: "auto" });
  });
});

describe("useAutoplay", () => {
  it("starts from the profile's, and saves a change for the next player", async () => {
    const { model, sent, profile } = fakeModel();
    const { result } = renderHook(() => useAutoplay(model));
    expect(result.current[0]).toBe(true);
    await act(async () => result.current[1](false));
    expect(result.current[0]).toBe(false);
    expect(sent).toEqual([{ autoplay: false }]);
    expect(profile.autoplay).toBe(false);
  });

  it("follows the profile's autoplay as another device changes it, before and after a save", async () => {
    const { model, profile, tell } = fakeModel(
      () => new Response(JSON.stringify({ autoplay: false })),
    );
    const { result } = renderHook(() => useAutoplay(model));
    act(() => {
      profile.autoplay = false;
      tell();
    });
    expect(result.current[0]).toBe(false);
    act(() => {
      profile.autoplay = true;
      tell();
    });
    expect(result.current[0]).toBe(true);
    await act(async () => result.current[1](false));
    expect(result.current[0]).toBe(false);
    act(() => {
      profile.autoplay = true;
      tell();
    });
    expect(result.current[0]).toBe(true);
  });

  it("reads an unset autoplay as on, and reports a change it could not save", async () => {
    const { model, profile } = fakeModel(() => new Response("{}", { status: 500 }));
    profile.autoplay = undefined;
    const { result } = renderHook(() => useAutoplay(model));
    expect(result.current[0]).toBe(true);
    await act(async () => result.current[1](false));
    expect(result.current[0]).toBe(false);
    expect(model.fail).toHaveBeenCalledWith(
      "player.autoplay",
      expect.anything(),
      "Couldn’t save Autoplay.",
    );
    expect(profile.autoplay).toBeUndefined();
  });
});

describe("useCountdown", () => {
  it("plays once it runs out with autoplay on", async () => {
    const play = vi.fn();
    const { result } = renderHook(() => useCountdown(true, play));
    expect(result.current[0]).toBe(COUNTDOWN_S);
    await act(() => vi.advanceTimersByTimeAsync((COUNTDOWN_S - 1) * 1000));
    expect(result.current[0]).toBe(1);
    expect(play).not.toHaveBeenCalled();
    await act(() => vi.advanceTimersByTimeAsync(1000));
    expect(result.current[0]).toBe(0);
    expect(play).toHaveBeenCalledOnce();
  });

  it("stands still with autoplay off, and counts from the top again once restarted and on", async () => {
    const play = vi.fn();
    const { result, rerender } = renderHook(({ on }) => useCountdown(on, play), {
      initialProps: { on: true },
    });
    await act(() => vi.advanceTimersByTimeAsync(4000));
    rerender({ on: false });
    await act(() => vi.advanceTimersByTimeAsync(60_000));
    expect(result.current[0]).toBe(COUNTDOWN_S - 4);
    expect(play).not.toHaveBeenCalled();
    act(() => result.current[1]());
    rerender({ on: true });
    expect(result.current[0]).toBe(COUNTDOWN_S);
    await act(() => vi.advanceTimersByTimeAsync(COUNTDOWN_S * 1000));
    expect(play).toHaveBeenCalledOnce();
  });
});

describe("useCountdown out of sight", () => {
  let seen: ReturnType<typeof vi.spyOn>;
  beforeEach(() => {
    seen = vi.spyOn(document, "visibilityState", "get").mockReturnValue("hidden");
  });
  afterEach(() => seen.mockRestore());

  it("holds still while the page is hidden when asked to, and counts on once it is back", async () => {
    const play = vi.fn();
    const { result } = renderHook(() => useCountdown(true, play, true));
    await act(() => vi.advanceTimersByTimeAsync(60_000));
    expect(result.current[0]).toBe(COUNTDOWN_S);
    expect(play).not.toHaveBeenCalled();
    seen.mockReturnValue("visible");
    await act(() => vi.advanceTimersByTimeAsync(COUNTDOWN_S * 1000));
    expect(play).toHaveBeenCalledOnce();
  });

  it("counts through a hidden page when not asked to", async () => {
    const play = vi.fn();
    renderHook(() => useCountdown(true, play));
    await act(() => vi.advanceTimersByTimeAsync(COUNTDOWN_S * 1000));
    expect(play).toHaveBeenCalledOnce();
  });
});

describe("useRolling", () => {
  it("calls started as the picture starts moving, not while it loads", () => {
    const c = { rolling: false } as PlayerController;
    const started = vi.fn();
    const { result, rerender } = renderHook(() => useRolling(c, started));
    expect(result.current).toBe(false);
    expect(started).not.toHaveBeenCalled();
    c.rolling = true;
    rerender();
    expect(result.current).toBe(true);
    expect(started).toHaveBeenCalledOnce();
    rerender();
    expect(started).toHaveBeenCalledOnce();
  });
});
