// The player behind the screen: starts the session, attaches its stream to the
// <video> element (hls.js for HLS, the element itself for a file), reports the
// position as the web client does, walks the plan on failure and ends the
// session on close. The screen draws its state and calls its methods.
import type Hls from "hls.js";
import { ok, serverUrl, type Api, type Schemas } from "@rabbit-ears/core";
import { epTitle, title as itemTitle } from "@rabbit-ears/core/data";
import { join, language } from "@rabbit-ears/core/format";
import { levelIndex, type Stream } from "@rabbit-ears/core/quality";
import type { Snapshot } from "./capabilities";
import { LONG_PAUSE_MS, Playback, REPORT_MS, srtToVtt, type Update } from "./playback";
import { START_WINDOW_MS, watchStart } from "./start-watch";

type HlsClass = typeof Hls;

export type Phase = "starting" | "playing" | "failed" | "closed";
/** Subtitles off, only the forced track the server sends, or a subtitle track's id. */
export type SubtitleChoice = "off" | "forced" | string;

export interface ControllerOptions {
  api: Api;
  /** The server's origin, which stream and sidecar paths are on. */
  base: string;
  profileId: string;
  itemId: string;
  /** Absent resumes from watch state; 0 starts from the beginning. */
  positionMs?: number;
  snapshot: () => Promise<Snapshot>;
  /** Reads a sidecar subtitle file. */
  fetchText: (url: string) => Promise<string>;
  report: (context: string, e: unknown) => void;
  loadHls: () => Promise<HlsClass>;
  hlsViaLibrary: () => Promise<boolean>;
  /**
   * The Xbox's WebView2 fails SourceBuffer.changeType, so hls.js keeps only the variants of the
   * start variant's codecs and never has to switch codec mid-stream.
   */
  xbox: boolean;
}

export const NO_WAY = "No way to play this on this device.";

export class PlayerController {
  phase: Phase = "starting";
  error: string | undefined;
  stream: Stream | undefined;
  title = "";
  /** An episode's code and name under the title. */
  line = "";
  /** The video played to its end: the screen closes. */
  ended = false;
  /** The picture has started moving since the stream was attached. */
  rolling = false;
  subtitle: SubtitleChoice = "forced";
  /** The full subtitle tracks of the file in play, for the menu. */
  subtitleTracks: Schemas["Track"][] = [];

  private pb: Playback;
  private video: HTMLVideoElement | undefined;
  private hls: Hls | undefined;
  // Bumped by every attach and by close; work begun under an older value is dropped.
  private gen = 0;
  // Where the stream was attached to start, until the element has moved there: the element reads
  // 0 before, and a report of that 0 would erase the resume point.
  private startMs: number | undefined;
  private pausedAt: number | undefined;
  private adjusting = false;
  private timer: ReturnType<typeof setInterval> | undefined;
  private stopStart: (() => void) | undefined;
  private off = new AbortController();
  private runtimeMs: number | undefined;
  private listeners = new Set<() => void>();

  constructor(private o: ControllerOptions) {
    this.pb = new Playback(o.api, {
      profileId: o.profileId,
      itemId: o.itemId,
      positionMs: o.positionMs,
      snapshot: o.snapshot,
    });
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  get positionMs(): number {
    if (!this.video || !this.stream) return this.o.positionMs ?? 0;
    return this.startMs ?? this.video.currentTime * 1000;
  }

  /** The element's length once known, else the title's runtime. */
  get durationMs(): number | undefined {
    const d = this.video?.duration;
    return d && Number.isFinite(d) ? d * 1000 : this.runtimeMs;
  }

  get paused(): boolean {
    return this.video?.paused ?? true;
  }

  async open(video: HTMLVideoElement) {
    this.video = video;
    this.listen(video);
    void this.name();
    try {
      const s = await this.pb.start();
      // Closed while the server was starting it: end the session, never play it.
      if (this.phase === "closed") return void (await this.pb.end().catch(() => {}));
      this.timer = setInterval(() => this.tick(), REPORT_MS);
      // The server may start a full track, as the profile's subtitle language picks one.
      this.subtitle = s.sidecars.find((sc) => !sc.forced)?.trackId ?? "forced";
      void this.loadTracks(s.mediaFileId);
      await this.attach(s, s.positionMs);
    } catch (e) {
      this.o.report("player.start", e);
      this.failed((e as Error).message || NO_WAY);
    }
  }

  togglePlay() {
    const v = this.video;
    if (!v || this.phase !== "playing") return;
    if (v.paused) void v.play()?.catch(() => {});
    else v.pause();
  }

  /** Moves to ms, within the video, and plays on. */
  seek(ms: number) {
    const v = this.video;
    if (!v || this.phase !== "playing") return;
    const end = this.durationMs ?? ms;
    v.currentTime = Math.max(0, Math.min(ms, end)) / 1000;
    this.startMs = undefined;
    if (v.paused) void v.play()?.catch(() => {});
    this.changed();
  }

  /** Stops playing and ends the session at the position reached. */
  async close() {
    if (this.phase === "closed") return;
    const at = !this.stream ? undefined : this.ended ? this.durationMs : this.positionMs;
    this.phase = "closed";
    this.gen++;
    clearInterval(this.timer);
    this.stopStart?.();
    this.off.abort();
    this.video?.pause();
    this.clearSource();
    this.changed();
    await this.pb.end(at).catch((e) => this.o.report("player.end", e));
  }

  private changed() {
    this.listeners.forEach((l) => l());
  }

  private failed(message: string) {
    if (this.phase === "closed") return;
    this.phase = "failed";
    this.error = message;
    this.stopStart?.();
    this.video?.pause();
    this.changed();
  }

  private tick() {
    if (this.video && !this.video.paused && !this.adjusting && this.phase === "playing")
      void this.pb.position(this.positionMs).catch(() => {});
  }

  private listen(video: HTMLVideoElement) {
    const on = (event: string, fn: () => void) =>
      video.addEventListener(event, fn, { signal: this.off.signal });
    const moved = () => {
      if (video.currentTime > 0) this.startMs = undefined;
    };
    on("timeupdate", () => (moved(), this.changed()));
    for (const e of ["durationchange", "loadedmetadata", "waiting"]) on(e, () => this.changed());
    on("playing", () => {
      this.rolling = true;
      this.changed();
    });
    on("pause", () => {
      this.changed();
      if (this.adjusting || this.phase !== "playing" || video.ended) return;
      this.pausedAt = Date.now();
      void this.pb.position(this.positionMs, true).catch(() => {});
    });
    on("play", () => {
      this.changed();
      const since = this.pausedAt;
      this.pausedAt = undefined;
      if (since === undefined || Date.now() - since < LONG_PAUSE_MS) return;
      if (!this.adjusting && this.phase === "playing") void this.resume();
    });
    on("seeked", () => {
      moved();
      this.changed();
      if (this.adjusting || this.phase !== "playing") return;
      void this.pb.position(this.positionMs, video.paused).catch(() => {});
    });
    on("ended", () => {
      this.ended = true;
      this.changed();
    });
    on("error", () => {
      if (video.error) void this.fail(video.error.message || `media error ${video.error.code}`);
    });
    // The console may suspend the app once it is out of sight: the position is kept first.
    document.addEventListener(
      "visibilitychange",
      () => {
        if (document.visibilityState !== "hidden" || this.adjusting || this.phase !== "playing")
          return;
        void this.pb.position(this.positionMs, video.paused, true).catch(() => {});
      },
      { signal: this.off.signal },
    );
  }

  private async name() {
    try {
      const { api, itemId } = this.o;
      const item = await ok(api.GET("/items/{itemId}", { params: { path: { itemId } } }));
      const edition = item.editions?.find((e) => e.isDefault);
      const minutes = item.metadata?.runtimeMinutes;
      this.runtimeMs = edition?.runtimeMs ?? (minutes ? minutes * 60_000 : undefined);
      if (item.kind === "episode") {
        this.title = item.showTitle ?? itemTitle(item);
        this.line = join(`S${item.seasonNumber ?? 0} E${item.episodeNumber ?? 0}`, epTitle(item));
      } else this.title = itemTitle(item);
      this.changed();
    } catch (e) {
      this.o.report("player.item", e);
    }
  }

  private clearSource() {
    this.hls?.destroy();
    this.hls = undefined;
    const v = this.video;
    if (!v) return;
    v.removeAttribute("src");
    dropTracks(v);
  }

  private async attach(s: Stream, atMs: number) {
    const video = this.video!;
    const mine = ++this.gen;
    this.stopStart?.();
    this.clearSource();
    this.stream = s;
    this.phase = "playing";
    this.error = undefined;
    this.rolling = false;
    this.startMs = atMs > 0 ? atMs : undefined;
    this.changed();
    const url = serverUrl(this.o.base, s.streamUrl);
    if (!url) {
      this.o.report("player.stream", new Error("The stream is not on this server."));
      return this.failed(NO_WAY);
    }
    this.stopStart = watchStart(video, START_WINDOW_MS, () => {
      if (mine === this.gen)
        void this.fail(`Playback did not start within ${START_WINDOW_MS / 1000} s`);
    });
    const start = atMs / 1000;
    if (s.streamKind === "hls" && (await this.o.hlsViaLibrary())) {
      const H = await this.o.loadHls();
      if (mine !== this.gen) return;
      // The server runs one encoder per session and a request for another rung takes it over:
      // no bandwidth probe on the lowest rung, and loading waits until the start level is chosen.
      // The forward buffer is the server's goal by length alone.
      const goal = s.bufferGoalSeconds;
      const x = new H({
        startPosition: start,
        autoStartLoad: false,
        testBandwidth: false,
        ...(goal ? { maxBufferLength: goal, maxBufferSize: 0 } : {}),
      });
      this.hls = x;
      x.on(H.Events.ERROR, (_e, d) => {
        if (d.fatal && mine === this.gen) void this.fail(`hls: ${d.type} ${d.details}`);
      });
      x.on(H.Events.MANIFEST_PARSED, () => {
        if (this.o.xbox)
          for (const i of foreignLevels(x.levels, levelIndex(x.levels, s))) x.removeLevel(i);
        const i = levelIndex(x.levels, s);
        x.startLevel = i;
        if (!s.auto && i >= 0) x.loadLevel = i;
        x.startLoad(start);
      });
      x.loadSource(url);
      x.attachMedia(video);
    } else {
      video.src = url;
      if (start > 0)
        video.addEventListener(
          "loadedmetadata",
          () => {
            // A seek made before the metadata came in stands.
            if (mine === this.gen && this.startMs !== undefined) video.currentTime = start;
          },
          { once: true },
        );
    }
    await this.sidecars(s, mine);
    if (mine !== this.gen) return;
    void video.play()?.catch(() => {});
  }

  /** Replaces the subtitle tracks with the stream's sidecars; one that fails to load is left out. */
  private async sidecars(s: Stream, mine: number) {
    const video = this.video!;
    const tracks: HTMLTrackElement[] = [];
    for (const sc of s.sidecars) {
      const url = serverUrl(this.o.base, sc.url);
      if (!url) continue;
      const text = await this.o.fetchText(url).catch((e) => {
        this.o.report("player.sidecar", e);
        return undefined;
      });
      if (text === undefined) continue;
      const vtt = sc.format === "srt" ? srtToVtt(text) : text;
      const tr = document.createElement("track");
      tr.kind = "subtitles";
      tr.src = URL.createObjectURL(new Blob([vtt], { type: "text/vtt" }));
      tr.srclang = sc.language ?? "";
      tr.label = sc.title || (sc.language ? language(sc.language) : "Subtitles");
      tr.dataset.id = sc.trackId;
      tr.dataset.forced = String(sc.forced);
      tracks.push(tr);
    }
    if (mine !== this.gen) return tracks.forEach((tr) => URL.revokeObjectURL(tr.src));
    dropTracks(video);
    video.append(...tracks);
    this.showTracks();
  }

  /** Shows the sidecar the choice names: the forced one for "forced", none for "off". */
  private showTracks() {
    const choice = this.subtitle;
    this.video?.querySelectorAll("track").forEach((tr) => {
      const shown = choice === "forced" ? tr.dataset.forced === "true" : tr.dataset.id === choice;
      tr.dataset.shown = String(shown);
      if (tr.track) tr.track.mode = shown ? "showing" : "disabled";
    });
  }

  private async loadTracks(mediaFileId: string) {
    const file = await ok(
      this.o.api.GET("/media-files/{mediaFileId}", { params: { path: { mediaFileId } } }),
    ).catch((e) => this.o.report("player.tracks", e));
    if (!file || this.stream?.mediaFileId !== mediaFileId) return;
    this.subtitleTracks = file.tracks.filter((t) => t.kind === "subtitle" && !t.forced);
    this.changed();
  }

  /** Picks subtitles: the server sends the track's sidecar, or burns a picture-based one in. */
  async selectSubtitles(choice: SubtitleChoice) {
    if (choice === this.subtitle) return;
    this.subtitle = choice;
    this.showTracks();
    this.changed();
    await this.tracks({
      subtitleTrackId: choice === "off" || choice === "forced" ? undefined : choice,
    });
  }

  private async fail(reason: string) {
    if (this.adjusting || this.phase !== "playing") return;
    this.adjusting = true;
    try {
      const u = await this.pb.failed(this.positionMs, reason);
      if (u) await this.apply(u);
      else this.failed(NO_WAY);
    } catch (e) {
      this.o.report("player.failure", e);
      this.failed((e as Error).message || NO_WAY);
    } finally {
      this.adjusting = false;
    }
  }

  // After a long pause it plays on once a report finds the session open, or a new one has started.
  private async resume() {
    const v = this.video!;
    this.adjusting = true;
    v.pause();
    try {
      const u = await this.pb.resume(this.positionMs);
      if (u) await this.apply(u);
    } catch (e) {
      this.o.report("player.resume", e);
      return this.failed((e as Error).message || NO_WAY);
    } finally {
      this.adjusting = false;
    }
    if (this.phase === "playing") void v.play()?.catch(() => {});
  }

  /** A server answer: restart switches stream at its position, continue keeps playing. */
  private async apply(u: Update) {
    if (u.action === "restart") await this.attach(u.stream, u.stream.positionMs);
    else {
      this.stream = u.stream;
      await this.sidecars(u.stream, this.gen);
    }
  }

  /** Replaces the session's selection of tracks. */
  private async tracks(sel: Schemas["TrackSelection"]) {
    if (this.phase !== "playing") return;
    const v = this.video!;
    const wasPlaying = !v.paused;
    this.adjusting = true;
    v.pause();
    try {
      await this.apply(await this.pb.tracks(sel, this.positionMs));
    } catch (e) {
      this.o.report("player.tracks", e);
    } finally {
      this.adjusting = false;
    }
    if (wasPlaying && this.phase === "playing") void v.play()?.catch(() => {});
    this.changed();
  }
}

function dropTracks(v: HTMLVideoElement) {
  v.querySelectorAll("track").forEach((t) => {
    if (t.src.startsWith("blob:")) URL.revokeObjectURL(t.src);
    t.remove();
  });
}

/**
 * The indexes, highest first, of the levels hls.js would change the SourceBuffer type to reach
 * from the level at keep (the first when keep is -1): another video codec family (it ignores
 * profile and level) or another audio codec string. A codec a level leaves unnamed differs from none.
 */
export function foreignLevels(
  levels: { videoCodec?: string; audioCodec?: string }[],
  keep: number,
): number[] {
  const k = levels[keep < 0 ? 0 : keep];
  if (!k) return [];
  const differs = (a: string | undefined, b: string | undefined, f: (c: string) => string) =>
    !!a && !!b && f(a) !== f(b);
  const video = (c: string) => c.split(".")[0].toLowerCase();
  const audio = (c: string) => c.toLowerCase();
  const out: number[] = [];
  levels.forEach((l, i) => {
    if (differs(l.videoCodec, k.videoCodec, video) || differs(l.audioCodec, k.audioCodec, audio))
      out.push(i);
  });
  return out.reverse();
}
