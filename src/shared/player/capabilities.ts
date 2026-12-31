// The capability snapshot every playback session starts with, as the web
// client reads it from the engine. Where no API answers, the fallback errs
// toward the server converting rather than a broken play.
import type { Schemas } from "@rabbit-ears/core";
import { AUTO, type Quality } from "@rabbit-ears/core/quality";

type Hdr = Schemas["HdrFormat"];
export type Snapshot = Schemas["CapabilitySnapshot"];

interface DecodeResult {
  supported: boolean;
  powerEfficient: boolean;
  smooth: boolean;
}
/** The slice of the engine the snapshot reads, so tests can supply a fake. */
export interface Env {
  decodingInfo(cfg: unknown): Promise<DecodeResult>;
  canPlayType(mime: string): string;
  hlsViaLibrary: boolean;
  screen: { width: number; height: number };
  pixelRatio: number;
  matches(query: string): boolean;
  connection?: { type?: string; saveData?: boolean };
  /** The server's host: the page's own is the shell's virtual host. */
  hostname: string;
  xbox: boolean;
  /** The output's channel count: reread opens the output again, as a change of devices does. */
  audioChannels(reread?: boolean): number;
}

// One probe per codec profile; profile is ffprobe's name, cs the RFC 6381 string.
const PROBES = [
  { codec: "h264", profile: "Baseline", cs: "avc1.42E033", level: 51, depth: 8 },
  { codec: "h264", profile: "Constrained Baseline", cs: "avc1.42E033", level: 51, depth: 8 },
  { codec: "h264", profile: "Main", cs: "avc1.4D4033", level: 51, depth: 8 },
  { codec: "h264", profile: "High", cs: "avc1.640033", level: 51, depth: 8 },
  { codec: "hevc", profile: "Main", cs: "hvc1.1.6.L153.B0", level: 153, depth: 8 },
  { codec: "hevc", profile: "Main 10", cs: "hvc1.2.4.L153.B0", level: 153, depth: 10 },
  { codec: "vp9", profile: "Profile 0", cs: "vp09.00.50.08", level: 0, depth: 8 },
  { codec: "vp9", profile: "Profile 2", cs: "vp09.02.50.10", level: 0, depth: 10 },
  { codec: "av1", profile: "Main", cs: "av01.0.13M.10", level: 0, depth: 10 },
] as const;
const SIZES = [
  [3840, 2160],
  [1920, 1080],
  [1280, 720],
] as const;
const AUDIO: Record<string, string> = {
  aac: 'audio/mp4; codecs="mp4a.40.2"',
  ac3: 'audio/mp4; codecs="ac-3"',
  eac3: 'audio/mp4; codecs="ec-3"',
  flac: 'audio/mp4; codecs="flac"',
  opus: 'audio/webm; codecs="opus"',
  mp3: "audio/mpeg",
  vorbis: 'audio/webm; codecs="vorbis"',
  alac: 'audio/mp4; codecs="alac"',
};
/**
 * The Xbox's WebView2 claims AC-3 and E-AC-3 but its MSE cannot decode them in
 * HLS fMP4, so the server must convert them.
 */
const XBOX_UNDECODED = new Set(["ac3", "eac3"]);
const CONTAINERS: Record<string, string> = {
  mp4: "video/mp4",
  webm: "video/webm",
  mkv: "video/x-matroska",
  flac: "audio/flac",
  mp3: "audio/mpeg",
};
const HLS_MIME = "application/vnd.apple.mpegurl";

export async function decoder(env: Env): Promise<Schemas["DecoderCapabilities"]> {
  // The server copies only to a hardware decoder within its limits, so a codec decoded
  // power-efficiently (the hardware signal) only up to some size gets two entries: in hardware up
  // to that size, and in software up to its ceiling.
  const found = new Map<string, Schemas["VideoDecoder"]>();
  const hdrDisplay = env.matches("(dynamic-range: high)");
  for (const p of PROBES) {
    let software = false;
    for (const [w, h] of SIZES) {
      const info = await env
        .decodingInfo({
          type: "file",
          video: {
            contentType: `video/mp4; codecs="${p.cs}"`,
            width: w,
            height: h,
            bitrate: 20_000_000,
            framerate: 60,
          },
        })
        .catch(() => undefined);
      // Largest size first: the first hit in hardware, and in software, is this profile's ceiling there.
      if (!info?.supported || (software && !info.powerEfficient)) continue;
      const key = `${p.codec} ${info.powerEfficient}`;
      const d = found.get(key) ?? {
        codec: p.codec,
        profiles: [],
        maxLevel: 0,
        hardware: info.powerEfficient,
        maxWidth: 1,
        maxHeight: 1,
        maxFrameRate: 30,
        maxBitDepth: 8,
        hdrFormats: [] as Hdr[],
      };
      d.profiles!.push(p.profile);
      d.maxLevel = Math.max(d.maxLevel!, p.level) || undefined;
      d.maxWidth = Math.max(d.maxWidth, w);
      d.maxHeight = Math.max(d.maxHeight, h);
      d.maxFrameRate = info.smooth ? 60 : Math.max(d.maxFrameRate, 30);
      d.maxBitDepth = Math.max(d.maxBitDepth, p.depth);
      // HDR10 output needs a 10-bit decode and an HDR display.
      if (p.depth >= 10 && hdrDisplay && !d.hdrFormats!.includes("hdr10"))
        d.hdrFormats!.push("hdr10");
      found.set(key, d);
      if (info.powerEfficient) break;
      software = true;
    }
  }
  // Baseline and Constrained Baseline share a probe.
  const videoCodecs = [...found.values()].map((d) => ({
    ...d,
    profiles: [...new Set(d.profiles)],
  }));
  const ok = (m: string) => env.canPlayType(m) !== "";
  return {
    protocols: ["http", ...(env.hlsViaLibrary || ok(HLS_MIME) ? (["hls"] as const) : [])],
    containers: Object.keys(CONTAINERS).filter((k) => ok(CONTAINERS[k])),
    videoCodecs,
    audioCodecs: Object.keys(AUDIO).filter(
      (k) => ok(AUDIO[k]) && !(env.xbox && XBOX_UNDECODED.has(k)),
    ),
    // Sidecars are drawn through <track>, which reads only WebVTT; the player converts SRT.
    subtitleFormats: ["webvtt", "srt"],
  };
}

export function display(env: Env): Schemas["DisplayCapabilities"] {
  return {
    width: Math.max(1, Math.round(env.screen.width * env.pixelRatio)),
    height: Math.max(1, Math.round(env.screen.height * env.pixelRatio)),
    // No web API reports the refresh rate; 60 is the common floor.
    refreshRate: 60,
    // The platform exposes only HDR yes or no; HDR10 is the format every HDR panel takes.
    hdrFormats: env.matches("(dynamic-range: high)") ? ["hdr10"] : [],
  };
}

export function audioRoute(env: Env, reread = false): Schemas["AudioRouteCapabilities"] {
  // A web engine never exposes passthrough, so every codec is decoded to PCM.
  return {
    channels: Math.min(8, Math.max(1, env.audioChannels(reread))),
    passthroughCodecs: [],
  };
}

// Whole-host match: loopback, RFC 1918 and link-local literals (IPv6 bracketed, as URL.hostname
// gives it), single-label names, and the suffixes reserved for home networks.
const PRIVATE =
  /^(localhost|(127|10)(\.\d{1,3}){3}|192\.168(\.\d{1,3}){2}|169\.254(\.\d{1,3}){2}|172\.(1[6-9]|2\d|3[01])(\.\d{1,3}){2}|\[(::1|f[cd][\da-f]{2}:.*|fe[89ab][\da-f]:.*)\]|[\w-]+|.+\.(local|lan|home\.arpa|internal))\.?$/i;
export function network(env: Env, q: Quality = AUTO): Schemas["NetworkPathCapabilities"] {
  return {
    // A server at a private address stands in for one discovered locally.
    discoveredLocally: PRIVATE.test(env.hostname),
    metered: env.connection?.type === "cellular",
    lowData: env.connection?.saveData === true,
    // A VPN is invisible to a page.
    vpn: false,
    // auto is always sent: the server treats a snapshot without it as a v1 client.
    ...(q.auto
      ? { auto: true }
      : { auto: false, ...(q.maxBitrate ? { maxBitrate: q.maxBitrate } : {}) }),
  };
}

/** env's snapshot; probe, when given, answers its decoder group. */
export async function snapshot(env: Env, q?: Quality, probe = decoder(env)): Promise<Snapshot> {
  return {
    decoder: await probe,
    display: display(env),
    audioRoute: audioRoute(env),
    network: network(env, q),
  };
}

/** Read once per launch, and again on a change of output devices: an AudioContext opens the output. */
let channels: number | undefined;

function outputChannels() {
  try {
    const ctx = new AudioContext();
    const n = ctx.destination.maxChannelCount;
    void ctx.close();
    return n || 2;
  } catch {
    return 2;
  }
}

/** The engine's Env, against the server at base. */
export function browserEnv(hlsViaLibrary: boolean, base: string): Env {
  let video: HTMLVideoElement | undefined;
  const conn = (navigator as unknown as { connection?: { type?: string; saveData?: boolean } })
    .connection;
  return {
    // async, so an engine without the API answers each probe unsupported rather than throwing.
    decodingInfo: async (cfg) =>
      navigator.mediaCapabilities.decodingInfo(cfg as MediaDecodingConfiguration),
    canPlayType: (m) =>
      (m.startsWith("audio/")
        ? new Audio()
        : (video ??= document.createElement("video"))
      ).canPlayType(m),
    hlsViaLibrary,
    // Read when asked: the window may since have moved to another display.
    get screen() {
      return { width: screen.width, height: screen.height };
    },
    get pixelRatio() {
      return window.devicePixelRatio || 1;
    },
    matches: (q) => window.matchMedia?.(q).matches ?? false,
    connection: conn,
    hostname: new URL(base).hostname,
    xbox: /Xbox/i.test(navigator.userAgent),
    audioChannels: (reread) =>
      (channels = reread ? outputChannels() : (channels ??= outputChannels())),
  };
}

export interface Groups {
  display: Schemas["DisplayCapabilities"];
  audioRoute: Schemas["AudioRouteCapabilities"];
  network: Schemas["NetworkPathCapabilities"];
}

interface Target {
  add(event: string, fn: () => void): void;
  remove(event: string, fn: () => void): void;
}

/** Calls onChange with only the groups whose value differs after a browser event; returns the unsubscribe. */
export function watchGroups(
  env: Env,
  onChange: (changed: Partial<Groups>) => void,
  target: Target,
): () => void {
  const read = (route: Groups["audioRoute"]): Groups => ({
    display: display(env),
    audioRoute: route,
    network: network(env),
  });
  let last = read(audioRoute(env));
  // The audio route is read again only when the output devices change.
  const check = (route = last.audioRoute) => {
    const now = read(route);
    const changed: Partial<Groups> = {};
    for (const k of ["display", "audioRoute", "network"] as const)
      if (JSON.stringify(now[k]) !== JSON.stringify(last[k]))
        (changed as Record<string, unknown>)[k] = now[k];
    last = now;
    if (Object.keys(changed).length) onChange(changed);
  };
  const on: [string, () => void][] = [
    ["resize", () => check()],
    ["dynamic-range", () => check()],
    ["connection", () => check()],
    ["devicechange", () => check(audioRoute(env, true))],
  ];
  on.forEach(([e, f]) => target.add(e, f));
  return () => on.forEach(([e, f]) => target.remove(e, f));
}

interface Source {
  isTypeSupported?: (type: string) => boolean;
}
interface Buffer {
  prototype?: { appendBuffer?: unknown; remove?: unknown };
}

/**
 * What hls.js's isSupported() returns, without loading the library: the chunk loads only when
 * playback starts. Pinned against the library in its test.
 */
export async function hlsLibrarySupported(): Promise<boolean> {
  const g = globalThis as unknown as Record<string, unknown>;
  const source = (g.ManagedMediaSource || g.MediaSource || g.WebKitMediaSource) as
    Source | undefined;
  if (!source) return false;
  const buffer = (g.SourceBuffer || g.WebKitSourceBuffer) as Buffer | undefined;
  if (
    buffer &&
    !(
      buffer.prototype &&
      typeof buffer.prototype.appendBuffer === "function" &&
      typeof buffer.prototype.remove === "function"
    )
  )
    return false;
  const { isTypeSupported } = source;
  if (typeof isTypeSupported !== "function") return false;
  const can = (kind: string, codec: string) =>
    isTypeSupported.call(source, `${kind}/mp4;codecs=${codec}`);
  return (
    ["avc1.42E01E,mp4a.40.2", "av01.0.01M.08", "vp09.00.50.08"].some((c) => can("video", c)) ||
    ["mp4a.40.2", "fLaC"].some((c) => can("audio", c))
  );
}

/** The decoder group and channel count are probed once per launch; the rest is read on every call. */
let decoderProbe: Promise<Snapshot["decoder"]> | undefined;

/** This device's snapshot against the server at base. */
export async function deviceSnapshot(base: string, quality?: Quality): Promise<Snapshot> {
  const env = browserEnv(await hlsLibrarySupported(), base);
  if (!decoderProbe) {
    const probe = decoder(env);
    decoderProbe = probe;
    // A failed probe is tried again next time.
    probe.catch(() => (decoderProbe = undefined));
  }
  return snapshot(env, quality, decoderProbe);
}

/** The browser events the groups change with, as watchGroups subscribes to them. */
export function browserTarget(): Target {
  const nav = navigator as unknown as { connection?: EventTarget };
  const on: Record<string, [EventTarget | undefined, string]> = {
    resize: [window, "resize"],
    "dynamic-range": [window.matchMedia?.("(dynamic-range: high)"), "change"],
    connection: [nav.connection, "change"],
    devicechange: [navigator.mediaDevices, "devicechange"],
  };
  return {
    add: (e, fn) => on[e]?.[0]?.addEventListener(on[e][1], fn),
    remove: (e, fn) => on[e]?.[0]?.removeEventListener(on[e][1], fn),
  };
}

/** Watches the groups of this device against the server at base. */
export const watchDevice = (base: string, onChange: (changed: Partial<Groups>) => void) =>
  // The groups read nothing the library decides.
  watchGroups(browserEnv(false, base), onChange, browserTarget());
