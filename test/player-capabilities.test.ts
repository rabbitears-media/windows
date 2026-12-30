import Hls from "hls.js";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  browserEnv,
  decoder,
  hlsLibrarySupported,
  network,
  snapshot,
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
