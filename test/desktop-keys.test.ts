import { afterEach, describe, expect, it, vi } from "vitest";
import { nextSubtitle, playerAction, wireMediaSession } from "../src/desktop/screens/player-keys";
import { shellAction } from "../src/desktop/shell-keys";

const key = (key: string, o: Partial<KeyboardEventInit> = {}) =>
  new KeyboardEvent("keydown", { key, ...o });

describe("playerAction", () => {
  it("maps the Mac player's keys, Space and K toggling, J/L and the arrows skipping", () => {
    expect(playerAction(key(" "))).toBe("toggle");
    expect(playerAction(key("k"))).toBe("toggle");
    expect(playerAction(key("K"))).toBe("toggle");
    expect(playerAction(key("ArrowLeft"))).toBe("back");
    expect(playerAction(key("j"))).toBe("back");
    expect(playerAction(key("ArrowRight"))).toBe("forward");
    expect(playerAction(key("l"))).toBe("forward");
    expect(playerAction(key("f"))).toBe("fullscreen");
    expect(playerAction(key("m"))).toBe("mute");
    expect(playerAction(key("Escape"))).toBe("escape");
  });

  it("changes the volume with Up and Down and the subtitles with C, as the Mac's player", () => {
    expect(playerAction(key("ArrowUp"))).toBe("louder");
    expect(playerAction(key("ArrowDown"))).toBe("quieter");
    expect(playerAction(key("c"))).toBe("subtitles");
  });

  it("leaves keys with a modifier, and others, to the page", () => {
    expect(playerAction(key("f", { ctrlKey: true }))).toBeUndefined();
    expect(playerAction(key("ArrowLeft", { altKey: true }))).toBeUndefined();
    expect(playerAction(key("k", { metaKey: true }))).toBeUndefined();
    expect(playerAction(key("x"))).toBeUndefined();
  });
});

describe("nextSubtitle", () => {
  it("steps from Off through the forced track and each track, then back to Off", () => {
    expect(nextSubtitle("off", ["a", "b"])).toBe("forced");
    expect(nextSubtitle("forced", ["a", "b"])).toBe("a");
    expect(nextSubtitle("a", ["a", "b"])).toBe("b");
    expect(nextSubtitle("b", ["a", "b"])).toBe("off");
    expect(nextSubtitle("forced", [])).toBe("off");
    // A choice no longer offered starts over.
    expect(nextSubtitle("gone", ["a"])).toBe("off");
  });
});

describe("shellAction", () => {
  it("opens the sections with Ctrl and their number, in the Mac's order", () => {
    expect(shellAction(key("1", { ctrlKey: true }), false)).toBe("home");
    expect(shellAction(key("2", { ctrlKey: true }), true)).toBe("movies");
    expect(shellAction(key("3", { ctrlKey: true }), false)).toBe("tv");
    expect(shellAction(key("4", { ctrlKey: true }), false)).toBeUndefined();
  });

  it("refreshes on Ctrl+R and lists the shortcuts on ? outside a text field", () => {
    expect(shellAction(key("r", { ctrlKey: true }), true)).toBe("refresh");
    expect(shellAction(key("?", { shiftKey: true }), false)).toBe("shortcuts");
    expect(shellAction(key("?", { shiftKey: true }), true)).toBeUndefined();
  });

  it("focuses search on Ctrl+F, in a field or not", () => {
    expect(shellAction(key("f", { ctrlKey: true }), false)).toBe("search");
    expect(shellAction(key("F", { ctrlKey: true }), true)).toBe("search");
  });

  it("goes forward on Alt+Right anywhere", () => {
    expect(shellAction(key("ArrowRight", { altKey: true }), true)).toBe("forward");
    expect(shellAction(key("ArrowRight"), false)).toBeUndefined();
  });

  it("goes back on Alt+Left anywhere and on Backspace outside a text field", () => {
    expect(shellAction(key("ArrowLeft", { altKey: true }), true)).toBe("back");
    expect(shellAction(key("Backspace"), false)).toBe("back");
    expect(shellAction(key("Backspace"), true)).toBeUndefined();
    expect(shellAction(key("ArrowLeft"), false)).toBeUndefined();
    expect(shellAction(key("f"), false)).toBeUndefined();
  });
});

describe("wireMediaSession", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("names what plays and routes each media key to its action, then lets go", () => {
    vi.stubGlobal(
      "MediaMetadata",
      class {
        constructor(public init: MediaMetadataInit) {}
      },
    );
    const handlers = new Map<string, (() => void) | null>();
    const session = {
      metadata: null as unknown,
      setActionHandler: (action: string, h: (() => void) | null) => handlers.set(action, h),
    };
    const calls: string[] = [];
    const off = wireMediaSession(session as unknown as MediaSession, "Sprite Fright", "S1 E2", {
      play: () => calls.push("play"),
      pause: () => calls.push("pause"),
      back: () => calls.push("back"),
      forward: () => calls.push("forward"),
      seekTo: () => {},
    });
    expect((session.metadata as { init: MediaMetadataInit }).init).toEqual({
      title: "Sprite Fright",
      artist: "S1 E2",
    });
    for (const a of ["play", "pause", "seekbackward", "seekforward", "previoustrack", "nexttrack"])
      handlers.get(a)!();
    expect(calls).toEqual(["play", "pause", "back", "forward", "back", "forward"]);
    off();
    expect([...handlers.values()].every((h) => h === null)).toBe(true);
    expect(session.metadata).toBeNull();
  });

  it("seeks to the second the system's scrubber names, in ms", () => {
    const handlers = new Map<string, ((d?: { seekTime?: number }) => void) | null>();
    const session = {
      metadata: null as unknown,
      setActionHandler: (a: string, h: ((d?: { seekTime?: number }) => void) | null) =>
        handlers.set(a, h),
    };
    const seen: number[] = [];
    const off = wireMediaSession(session as unknown as MediaSession, "Sprite Fright", "", {
      play: () => {},
      pause: () => {},
      back: () => {},
      forward: () => {},
      seekTo: (ms) => seen.push(ms),
    });
    handlers.get("seekto")!({ seekTime: 90.5 });
    handlers.get("seekto")!({});
    expect(seen).toEqual([90500]);
    off();
    expect(handlers.get("seekto")).toBeNull();
  });

  it("plays what follows on next track, when a title follows", () => {
    const handlers = new Map<string, (() => void) | null>();
    const session = {
      metadata: null as unknown,
      setActionHandler: (action: string, h: (() => void) | null) => handlers.set(action, h),
    };
    const calls: string[] = [];
    wireMediaSession(session as unknown as MediaSession, "Sprite Fright", "", {
      play: () => {},
      pause: () => {},
      back: () => {},
      forward: () => calls.push("forward"),
      seekTo: () => {},
      next: () => calls.push("next"),
    });
    handlers.get("nexttrack")!();
    expect(calls).toEqual(["next"]);
  });
});
