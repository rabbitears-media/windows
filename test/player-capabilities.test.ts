import Hls from "hls.js";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  browserEnv,
  browserTarget,
  decoder,
  hlsLibrarySupported,
  network,
  snapshot,
  watchGroups,
  type Env,
} from "../src/shared/player/capabilities";

const XBOX_UA =
  "Mozilla/5.0 (Windows NT 10.0; Win64; x64; Xbox; Xbox Series X) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36 Edg/120.0.0.0";

const env = (over: Partial<Env> = {}): Env => ({
  decodingInfo: async (cfg) => {
    const c = (cfg as { video: { contentType: string } }).video;
    return c.contentType.includes("avc1")
      ? { supported: true, powerEfficient: true, smooth: true }
      : { supported: false, powerEfficient: false, smooth: false };
  },
  // An engine that claims every audio codec, AC-3 and E-AC-3 among them.
  canPlayType: (m) => (/^video\/(mp4|webm)|^audio\//.test(m) ? "probably" : ""),
  hlsViaLibrary: true,
  screen: { width: 1920, height: 1080 },
  pixelRatio: 1,
  matches: () => false,
  hostname: "192.168.1.20",
  xbox: false,
  audioChannels: () => 6,
  ...over,
});

describe("decoder group", () => {
  it("keeps AC-3 and E-AC-3 where the engine claims them off an Xbox", async () => {
    const d = await decoder(env());
    expect(d.audioCodecs).toEqual(expect.arrayContaining(["aac", "ac3", "eac3"]));
  });

  it("drops AC-3 and E-AC-3 on an Xbox, whatever the engine claims, so the server converts", async () => {
    const d = await decoder(env({ xbox: true }));
    expect(d.audioCodecs).toContain("aac");
    expect(d.audioCodecs).not.toContain("ac3");
    expect(d.audioCodecs).not.toContain("eac3");
  });

  it("offers HLS through hls.js and probes video codecs", async () => {
    const d = await decoder(env());
    expect(d.protocols).toEqual(["http", "hls"]);
    expect(d.videoCodecs.map((c) => c.codec)).toEqual(["h264"]);
    expect((await decoder(env({ hlsViaLibrary: false }))).protocols).toEqual(["http"]);
  });
});

describe("network group", () => {
  it.each([
    ["192.168.1.20", true],
    ["nas.local", true],
    ["media.example.com", false],
  ])("treats server host %s as local: %s", (hostname, local) => {
    expect(network(env({ hostname })).discoveredLocally).toBe(local);
  });

  it("always sends auto, so the server reads a v2 client", () => {
    expect(network(env())).toMatchObject({ auto: true, vpn: false, metered: false });
  });
});

describe("watchGroups", () => {
  const fakeTarget = () => {
    const listeners = new Map<string, () => void>();
    return {
      listeners,
      add: (e: string, f: () => void) => listeners.set(e, f),
      remove: (e: string) => listeners.delete(e),
    };
  };

  it("emits only the groups that changed", () => {
    const target = fakeTarget();
    const cur = { screen: { width: 1920, height: 1080 }, connection: {} as Env["connection"] };
    const seen: unknown[] = [];
    const stop = watchGroups(
      {
        ...env(),
        get screen() {
          return cur.screen;
        },
        get connection() {
          return cur.connection;
        },
      } as Env,
      (c) => seen.push(Object.keys(c)),
      target,
    );
    target.listeners.get("resize")!();
    expect(seen).toEqual([]);
    cur.screen = { width: 2560, height: 1440 };
    target.listeners.get("resize")!();
    cur.connection = { saveData: true };
    target.listeners.get("connection")!();
    expect(seen).toEqual([["display"], ["network"]]);
    stop();
    expect(target.listeners.size).toBe(0);
  });

  it("sends the display when the window moves to an HDR screen", () => {
    const target = fakeTarget();
    let hdr = false;
    const seen: unknown[] = [];
    watchGroups(env({ matches: () => hdr }), (c) => seen.push(c), target);
    hdr = true;
    target.listeners.get("dynamic-range")!();
    expect(seen).toEqual([
      { display: { width: 1920, height: 1080, refreshRate: 60, hdrFormats: ["hdr10"] } },
    ]);
  });

  it("reads the audio channels again only when the output devices change", () => {
    const target = fakeTarget();
    let channels = 2;
    const audioChannels = vi.fn(() => channels);
    const seen: unknown[] = [];
    watchGroups(env({ audioChannels }), (c) => seen.push(c), target);
    expect(audioChannels).toHaveBeenCalledTimes(1);
    channels = 6;
    target.listeners.get("resize")!();
    target.listeners.get("connection")!();
    expect(audioChannels).toHaveBeenCalledTimes(1);
    target.listeners.get("devicechange")!();
    expect(audioChannels).toHaveBeenCalledTimes(2);
    expect(audioChannels).toHaveBeenLastCalledWith(true);
    expect(seen).toEqual([{ audioRoute: { channels: 6, passthroughCodecs: [] } }]);
  });
});

describe("browserTarget", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("calls back on each browser event the groups depend on, until removed", () => {
    const hdr = new EventTarget();
    const conn = new EventTarget();
    const devices = new EventTarget();
    vi.stubGlobal("matchMedia", () => hdr);
    vi.stubGlobal("navigator", { ...navigator, connection: conn, mediaDevices: devices });
    const t = browserTarget();
    const fns = {
      resize: vi.fn(),
      "dynamic-range": vi.fn(),
      connection: vi.fn(),
      devicechange: vi.fn(),
    };
    for (const [e, f] of Object.entries(fns)) t.add(e, f);
    window.dispatchEvent(new Event("resize"));
    hdr.dispatchEvent(new Event("change"));
    conn.dispatchEvent(new Event("change"));
    devices.dispatchEvent(new Event("devicechange"));
    for (const f of Object.values(fns)) expect(f).toHaveBeenCalledTimes(1);
    for (const [e, f] of Object.entries(fns)) t.remove(e, f);
    window.dispatchEvent(new Event("resize"));
    hdr.dispatchEvent(new Event("change"));
    for (const f of Object.values(fns)) expect(f).toHaveBeenCalledTimes(1);
  });

  it("listens to nothing the engine lacks", () => {
    vi.stubGlobal("matchMedia", undefined);
    vi.stubGlobal("navigator", { ...navigator, connection: undefined, mediaDevices: undefined });
    const t = browserTarget();
    expect(() => t.add("devicechange", () => {})).not.toThrow();
    expect(() => t.remove("dynamic-range", () => {})).not.toThrow();
  });
});

describe("browserEnv", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("reads the host from the server's address, not the page's virtual host", () => {
    expect(location.hostname).not.toBe("10.0.0.5");
    expect(browserEnv(true, "http://10.0.0.5:8096").hostname).toBe("10.0.0.5");
    expect(browserEnv(true, "https://media.example.com").hostname).toBe("media.example.com");
  });

  it("knows an Xbox by its user agent", () => {
    expect(browserEnv(true, "http://10.0.0.5").xbox).toBe(false);
    vi.stubGlobal("navigator", { ...navigator, userAgent: XBOX_UA });
    expect(browserEnv(true, "http://10.0.0.5").xbox).toBe(true);
  });

  it("reads the screen and pixel ratio when asked, so a display change is seen", () => {
    vi.stubGlobal("screen", { width: 1512, height: 982 });
    vi.stubGlobal("devicePixelRatio", 2);
    const e = browserEnv(false, "http://10.0.0.5");
    vi.stubGlobal("screen", { width: 3840, height: 2160 });
    vi.stubGlobal("devicePixelRatio", 1);
    expect([e.screen, e.pixelRatio]).toEqual([{ width: 3840, height: 2160 }, 1]);
  });

  it("builds a snapshot whose network group is the server's and whose audio skips AC-3 on an Xbox", async () => {
    const s = await snapshot(env({ hostname: "media.example.com", xbox: true }));
    expect(Object.keys(s).sort()).toEqual(["audioRoute", "decoder", "display", "network"]);
    expect(s.network.discoveredLocally).toBe(false);
    expect(s.decoder.audioCodecs).not.toContain("ac3");
    expect(s.display).toMatchObject({ width: 1920, height: 1080 });
    expect(s.audioRoute).toEqual({ channels: 6, passthroughCodecs: [] });
  });
});

describe("deviceSnapshot", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it("opens the audio output and makes a video element once per launch, not per snapshot", async () => {
    vi.resetModules();
    const { deviceSnapshot } = await import("../src/shared/player/capabilities");
    let opened = 0;
    vi.stubGlobal(
      "AudioContext",
      class {
        destination = { maxChannelCount: 6 };
        constructor() {
          opened++;
        }
        close = async () => {};
      },
    );
    const make = vi.spyOn(document, "createElement");
    const videos = () => make.mock.calls.filter(([tag]) => tag === "video").length;
    expect((await deviceSnapshot("http://10.0.0.5")).audioRoute.channels).toBe(6);
    const made = videos();
    expect((await deviceSnapshot("http://10.0.0.5")).audioRoute.channels).toBe(6);
    expect(opened).toBe(1);
    expect(videos()).toBe(made);
  });

  it("opens the audio output again on a device change, and later snapshots keep what it read", async () => {
    vi.resetModules();
    const { browserEnv: fresh, deviceSnapshot } = await import("../src/shared/player/capabilities");
    let channels = 2;
    vi.stubGlobal(
      "AudioContext",
      class {
        destination = { maxChannelCount: channels };
        close = async () => {};
      },
    );
    const e = fresh(true, "http://10.0.0.5");
    expect(e.audioChannels()).toBe(2);
    channels = 6;
    expect(e.audioChannels()).toBe(2);
    expect(e.audioChannels(true)).toBe(6);
    expect((await deviceSnapshot("http://10.0.0.5")).audioRoute.channels).toBe(6);
  });
});

const mse = (ok: (t: string) => boolean) => {
  const C = function () {} as unknown as { isTypeSupported: (t: string) => boolean };
  C.isTypeSupported = ok;
  return C;
};

describe("hlsLibrarySupported", () => {
  afterEach(() => vi.unstubAllGlobals());

  const cases: Record<string, Record<string, unknown>> = {
    "no MediaSource": {},
    "MediaSource, h264": { MediaSource: mse((t) => t.includes("avc1")) },
    "MediaSource, nothing supported": { MediaSource: mse(() => false) },
    "SourceBuffer without remove": {
      MediaSource: mse(() => true),
      SourceBuffer: { prototype: { appendBuffer: () => {} } },
    },
  };

  it.each(Object.entries(cases))("matches hls.js: %s", async (_name, globals) => {
    for (const k of [
      "MediaSource",
      "ManagedMediaSource",
      "WebKitMediaSource",
      "SourceBuffer",
      "WebKitSourceBuffer",
    ])
      vi.stubGlobal(k, undefined);
    for (const [k, v] of Object.entries(globals)) vi.stubGlobal(k, v);
    expect(await hlsLibrarySupported()).toBe(Hls.isSupported());
  });
});
