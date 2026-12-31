// The player behind the screen: starts the session, attaches its stream to the
// <video> element (hls.js for HLS, the element itself for a file), reports the
// position as the web client does and the throughput and stalls as the spec
// asks, walks the plan on failure, at the end offers what plays next, and ends
// the session on close, skipping intros and credits by the profile's modes.
// The screen draws its state and calls its methods.
import type Hls from "hls.js";
import { ApiError, ok, serverUrl, type Api, type Schemas } from "@rabbit-ears/core";
import { epCode, epTitle, title as itemTitle, upNext } from "@rabbit-ears/core/data";
import { join, language } from "@rabbit-ears/core/format";
import { containerLine, type Container } from "@rabbit-ears/core/progress";
import { levelIndex, rungTelemetry, type Level, type Stream } from "@rabbit-ears/core/quality";
import { Skips, skipMode, skipTo, type Segment, type SkipMode } from "@rabbit-ears/core/segments";
import type { Groups, Snapshot } from "./capabilities";
import {
  Ended,
  LONG_PAUSE_MS,
  Playback,
  THROUGHPUT_MS,
  srtToVtt,
  type StartOptions,
  type Update,
} from "./playback";
import { START_WINDOW_MS, watchStart } from "./start-watch";

type HlsClass = typeof Hls;

/** up-next: the video has ended and upNext names what plays next. */
export type Phase = "starting" | "playing" | "up-next" | "failed" | "closed";
type Start = Omit<StartOptions, "profileId" | "snapshot" | "subtitleTrackId">;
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
  /** Absent plays the default edition. */
  editionId?: string;
  /** Absent leaves the audio track to the server; a title that follows always does. */
  audioTrackId?: string;
  /** The playing profile's audio language; a file played whole plays its first track in it. */
  audioLanguage?: () => string | undefined;
  /** The playlist it plays in, at row index of its play order. */
  playlistId?: string;
  index?: number;
  /** The collection it plays in; not with playlistId. */
  collectionId?: string;
  snapshot: () => Promise<Snapshot>;
  /** Reads a sidecar subtitle file. */
  fetchText: (url: string) => Promise<string>;
  /** Reports e, and shows message when given. */
  report: (context: string, e: unknown, message?: string) => void;
  loadHls: () => Promise<HlsClass>;
  hlsViaLibrary: () => Promise<boolean>;
  /**
   * The Xbox's WebView2 fails SourceBuffer.changeType, so hls.js keeps only the variants of the
   * start variant's codecs and never has to switch codec mid-stream. The Xbox app may not play in
   * the background (its hevcPlayback capability), so going out of sight pauses.
   */
  xbox: boolean;
  /** At the end, asks the server what plays next and offers it; otherwise the end sets ended. */
  askNext?: boolean;
  /** The playing profile's intro and credits modes; each absent one is button. */
  skipModes?: () => { introSkip?: SkipMode; creditsSkip?: SkipMode };
  /** Each title played, with its show, once the server has where its session ended. */
  played?: (title: { id: string; showId?: string }) => void;
  /**
   * Calls onChange with the capability groups that change while a stream plays: the display, audio
   * route and network path. The function returned stops it.
   */
  watchGroups?: (onChange: (changed: Partial<Groups>) => void) => () => void;
  /** Calls moved with each session another device takes with Move here, until the function returned is called. */
  onMoved?: (moved: (sessionId: string) => void) => () => void;
  /**
   * Calls ended with each session that ends, here or on another device, and with none when an end
   * may have gone unheard, until the function returned is called.
   */
  onEnded?: (ended: (sessionId?: string) => void) => () => void;
}

export const NO_WAY = "No way to play this on this device.";

/** What the player says when e stopped it: a 409 is the server finding no way to play the title. */
const cannotPlay = (e: unknown) =>
  e instanceof ApiError && e.status === 409 ? NO_WAY : (e as Error).message || NO_WAY;

/**
 * The waits before each new read of a sidecar whose read failed: the server's first read of a
 * file's text subtitles extracts them from the whole file, which can outlast the shell's bound on
 * a request, and runs on for a later read to collect.
 */
export const SIDECAR_RETRY_MS = [10_000, 20_000, 40_000, 80_000];

export class PlayerController {
  phase: Phase = "starting";
  error: string | undefined;
  stream: Stream | undefined;
  title = "";
  /** An episode's code and name under the title. */
  line = "";
  /** The image path of the item's own poster, as the server gives it. */
  poster: string | undefined;
  /** The video played to its end with nothing to follow: the screen closes. */
  ended = false;
  /**
   * Why the session in play ended without this player: another device took it with Move here, or
   * the server's admin stopped it. The screen closes and says so.
   */
  notice: string | undefined;
  /** What plays next, while the phase is up-next, with its place in the playlist or collection. */
  upNext: { title: string; line?: string } | undefined;
  /** The picture has started moving since the stream was attached. */
  rolling = false;
  subtitle: SubtitleChoice = "forced";
  /** The full subtitle tracks of the file in play, for the menu. */
  subtitleTracks: Schemas["Track"][] = [];
  // The file's audio tracks in stream order, once read: the order the browser lists them in.
  private fileAudio: Schemas["Track"][] | undefined;
  /** The intro or credits whose Skip control shows. */
  segment: Segment | undefined;
  /** The variant hls.js has switched to in the stream in play, once it has. */
  level: Level | undefined;

  // The session the latest begin made: through a Next's end of it, close waits on that end.
  private pb: Playback;
  private cur: Start;
  private next: Start | undefined;
  // What a Next before the end plays, once the server has named it.
  private following: Start | undefined;
  private video: HTMLVideoElement | undefined;
  private hls: Hls | undefined;
  // Bumped by every attach and by close; work begun under an older value is dropped.
  private gen = 0;
  // Where the stream was attached to start, until the element has moved there: the element reads
  // 0 before, and a report of that 0 would erase the resume point.
  private startMs: number | undefined;
  private pausedAt: number | undefined;
  // The subtitle or audio pick waiting on its answer.
  private pick: { playing: boolean } | undefined;
  private adjusting = false;
  private telemetry: ReturnType<typeof setInterval> | undefined;
  // The stalls of the item in play, which every throughput report carries.
  private stalls = 0;
  private stopStart: (() => void) | undefined;
  private stopGroups: (() => void) | undefined;
  // Set as the video's end ends the session and names the title, which close then leaves alone.
  private named = false;
  private closing: Promise<void> | undefined;
  private off = new AbortController();
  // Aborted once the sidecars being read are no longer the element's: their reads stop.
  private sidecarsOff: AbortController | undefined;
  private runtimeMs: number | undefined;
  private listeners = new Set<() => void>();
  private ticks = new Set<() => void>();
  // The file in play's segments, once it has been read.
  private skips: Skips | undefined;
  private fileMs: number | undefined;
  // The show of the item in play, once it is read.
  private showId: string | undefined;

  constructor(private o: ControllerOptions) {
    this.cur = {
      itemId: o.itemId,
      positionMs: o.positionMs,
      editionId: o.editionId,
      audioTrackId: o.audioTrackId,
      playlistId: o.playlistId,
      index: o.index,
      collectionId: o.collectionId,
    };
    this.pb = this.playback(this.cur);
  }

  private playback(start: Start) {
    return new Playback(this.o.api, {
      ...start,
      profileId: this.o.profileId,
      snapshot: this.o.snapshot,
    });
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  /**
   * Calls listener as the position moves on while the page is in sight, and once as it comes back
   * into sight; subscribe's listeners are not called for that.
   */
  onPosition(listener: () => void): () => void {
    this.ticks.add(listener);
    return () => this.ticks.delete(listener);
  }

  get positionMs(): number {
    if (!this.video || !this.stream) return this.cur.positionMs ?? 0;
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
    for (const off of [
      this.o.onMoved?.((sessionId) => void this.endedBy(sessionId, "Moved to another device")),
      this.o.onEnded?.((sessionId) => void this.endedBy(sessionId ?? this.stream?.sessionId)),
    ])
      if (off) this.off.signal.addEventListener("abort", off);
    await this.begin();
  }

  /**
   * sessionId ended: another device took it with Move here, or it ended otherwise. The one in play
   * says why, or fallback when the server can't; an end this player made itself is not read.
   */
  private async endedBy(sessionId: string | undefined, fallback?: string) {
    if (!sessionId || this.stream?.sessionId !== sessionId || this.closing || this.named) return;
    const notice = (await this.pb.notice()) ?? fallback;
    if (notice === undefined || this.phase === "closed") return;
    this.notice = notice;
    this.changed();
  }

  private async begin() {
    const pb = (this.pb = this.playback(this.cur));
    void this.name();
    try {
      const s = await pb.start();
      // Closed while the server was starting it: close ends the session; never play it.
      if (this.phase === "closed") return;
      void this.peek();
      this.telemetry = setInterval(() => void this.throughput(), THROUGHPUT_MS);
      // The server may start a full track, as the profile's subtitle language picks one.
      this.subtitle = s.sidecars.find((sc) => !sc.forced)?.trackId ?? "forced";
      void this.loadTracks(s.mediaFileId);
      await this.attach(s, s.positionMs);
    } catch (e) {
      this.o.report("player.start", e);
      this.failed(cannotPlay(e));
    }
  }

  togglePlay() {
    const v = this.video;
    if (!v || this.phase !== "playing") return;
    if (v.paused) void v.play()?.catch(() => {});
    else v.pause();
  }

  /**
   * The viewer's move to ms, within the video, playing on unless it stays paused. A segment it
   * lands in shows its Skip control, and auto leaves it.
   */
  seek(ms: number, stayPaused = false) {
    if (!this.video || this.phase !== "playing") return;
    this.skips?.seeked(this.clamp(ms));
    this.moveTo(ms, stayPaused);
  }

  /** Skips the segment whose Skip control shows: credits near the end end the video. */
  skipSegment() {
    if (this.segment) this.moveTo(skipTo(this.segment, this.lengthMs ?? Infinity), true);
  }

  private clamp(ms: number) {
    return Math.max(0, Math.min(ms, this.durationMs ?? ms));
  }

  private moveTo(ms: number, stayPaused = false) {
    const v = this.video;
    if (!v || this.phase !== "playing") return;
    v.currentTime = this.clamp(ms) / 1000;
    this.startMs = undefined;
    if (v.paused && !stayPaused) void v.play()?.catch(() => {});
    this.changed();
  }

  /** The element's length, else the file's. */
  private get lengthMs() {
    const d = this.video?.duration;
    return d && Number.isFinite(d) ? d * 1000 : this.fileMs;
  }

  /** Shows the Skip control of the segment at the playhead, or skips it in auto. */
  private atSegment() {
    if (!this.skips || this.phase !== "playing" || this.startMs !== undefined) return;
    const { show, skip } = this.skips.at(this.video!.currentTime * 1000, this.lengthMs);
    this.segment = show;
    if (skip) this.moveTo(skipTo(skip, this.lengthMs ?? Infinity), true);
  }

  /** Plays what upNext names from its start, in place of the video that ended. */
  async playNext() {
    const next = this.next;
    if (this.phase !== "up-next" || !next) return;
    this.load(next);
    await this.begin();
  }

  /** A title follows the one in play, which skipToNext plays. */
  get hasNext(): boolean {
    return !!this.following;
  }

  /** Ends the session at the position reached and plays what follows from its start. */
  async skipToNext() {
    const next = this.following;
    if (this.phase !== "playing" || this.adjusting || !next) return;
    const { pb, cur, showId } = this;
    const at = this.positionMs;
    clearInterval(this.telemetry);
    this.load(next);
    this.video?.pause();
    await pb.end(at).catch((e) => this.o.report("player.end", e));
    this.o.played?.({ id: cur.itemId, showId });
    if (!this.closing) await this.begin();
  }

  /** In place of the title in play, from the start of its session. */
  private load(next: Start) {
    this.cur = next;
    this.next = undefined;
    this.following = undefined;
    this.upNext = undefined;
    this.phase = "starting";
    this.stream = undefined;
    this.title = "";
    this.line = "";
    this.poster = undefined;
    this.runtimeMs = undefined;
    this.subtitleTracks = [];
    this.fileAudio = undefined;
    this.skips = undefined;
    this.segment = undefined;
    this.fileMs = undefined;
    this.rolling = false;
    this.stalls = 0;
    this.named = false;
    this.gen++;
    this.clearSource();
    this.changed();
  }

  /** Stops playing and ends the session at the position reached; every call waits for that end. */
  close(): Promise<void> {
    return (this.closing ??= this.shutdown());
  }

  private async shutdown() {
    const at =
      !this.stream || this.named ? undefined : this.ended ? this.durationMs : this.positionMs;
    this.phase = "closed";
    this.gen++;
    clearInterval(this.telemetry);
    this.stopStart?.();
    this.off.abort();
    this.video?.pause();
    this.clearSource();
    this.changed();
    // The end waits for a start in flight, and for an end already begun; the desktop window waits on
    // this to close.
    await this.pb.end(at).catch((e) => this.o.report("player.end", e));
    if (at !== undefined) this.o.played?.({ id: this.cur.itemId, showId: this.showId });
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

  private listen(video: HTMLVideoElement) {
    const on = (event: string, fn: () => void) =>
      video.addEventListener(event, fn, { signal: this.off.signal });
    const moved = () => {
      if (video.currentTime > 0) this.startMs = undefined;
    };
    const hidden = () => document.visibilityState === "hidden";
    const ticked = () => this.ticks.forEach((l) => l());
    on("timeupdate", () => {
      moved();
      const shown = this.segment;
      this.atSegment();
      if (this.segment !== shown) this.changed();
      if (!hidden()) ticked();
    });
    for (const e of ["durationchange", "loadedmetadata"]) on(e, () => this.changed());
    on("waiting", () => {
      this.changed();
      // A wait for data once the picture has moved, not for a seek, is a stall.
      if (this.rolling && !video.seeking) void this.stalled();
    });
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
    // Playing on is reported as a pause is: the throughput report leaves the session paused.
    on("play", () => {
      this.changed();
      const since = this.pausedAt;
      this.pausedAt = undefined;
      if (since === undefined || this.adjusting || this.phase !== "playing") return;
      if (Date.now() - since >= LONG_PAUSE_MS) void this.resume();
      else void this.pb.position(this.positionMs).catch(() => {});
    });
    on("seeked", () => {
      moved();
      this.changed();
      if (this.adjusting || this.phase !== "playing") return;
      void this.pb.position(this.positionMs, video.paused).catch(() => {});
    });
    on("ended", () => {
      this.segment = undefined;
      void this.over();
    });
    on("error", () => {
      if (video.error) void this.fail(video.error.message || `media error ${video.error.code}`);
    });
    // The console may suspend the app once it is out of sight: the position is kept first.
    document.addEventListener(
      "visibilitychange",
      () => {
        if (!hidden()) return ticked();
        if (this.adjusting || this.phase !== "playing") return;
        if (this.o.xbox) video.pause();
        void this.pb.position(this.positionMs, video.paused, true).catch(() => {});
      },
      { signal: this.off.signal },
    );
  }

  private async name() {
    try {
      const { itemId, editionId } = this.cur;
      const item = await ok(this.o.api.GET("/items/{itemId}", { params: { path: { itemId } } }));
      const edition = item.editions?.find((e) => (editionId ? e.id === editionId : e.isDefault));
      const minutes = item.metadata?.runtimeMinutes;
      this.showId = item.showId;
      this.poster = item.posterUrl;
      this.runtimeMs = edition?.runtimeMs ?? (minutes ? minutes * 60_000 : undefined);
      if (item.kind === "episode") {
        this.title = item.showTitle ?? itemTitle(item);
        this.line = join(epCode(item), epTitle(item));
      } else this.title = itemTitle(item);
      this.changed();
    } catch (e) {
      this.o.report("player.item", e);
    }
  }

  /**
   * Played to its end. Asked, the session ends at its length first, as playing to the end moves a
   * playlist or collection on, and then the server says what follows; with nothing, ended is set.
   */
  private async over() {
    if (!this.o.askNext || this.phase !== "playing") {
      this.ended = true;
      return this.changed();
    }
    clearInterval(this.telemetry);
    this.stopStart?.();
    this.named = true;
    const pb = this.pb;
    const cur = this.cur;
    await pb.end(this.durationMs).catch((e) => this.o.report("player.end", e));
    this.o.played?.({ id: cur.itemId, showId: this.showId });
    const ctx = this.ctx;
    const n = await upNext(ctx, cur.itemId, cur).catch((e) => this.o.report("player.next", e));
    const container: Container | undefined = cur.playlistId
      ? { kind: "playlist", id: cur.playlistId }
      : cur.collectionId
        ? { kind: "collection", id: cur.collectionId }
        : undefined;
    const line =
      n && container
        ? await containerLine(ctx, container, n).catch((e) => this.o.report("player.place", e))
        : undefined;
    if (this.phase !== "playing" || this.pb !== pb) return;
    if (!n) {
      this.ended = true;
      return this.changed();
    }
    this.next = startOf(n, cur);
    this.upNext = { title: n.title, line: line || undefined };
    this.phase = "up-next";
    this.changed();
  }

  private get ctx() {
    return { api: this.o.api, profile: { id: this.o.profileId } };
  }

  /** Learns, when asked what plays next, what follows the title in play, for a Next before the end. */
  private async peek() {
    const cur = this.cur;
    if (!this.o.askNext) return;
    const n = await upNext(this.ctx, cur.itemId, cur).catch((e) => this.o.report("player.next", e));
    if (!n || this.cur !== cur || this.phase === "closed") return;
    this.following = startOf(n, cur);
    this.changed();
  }

  /** Throughput as the element and hls.js measure it; a restart answer plays the new stream. */
  private async throughput() {
    const v = this.video;
    if (!v || v.paused || this.adjusting || this.phase !== "playing") return;
    const b = v.buffered;
    const sessionId = this.stream!.sessionId;
    const u = await this.pb
      .throughput({
        measuredBitrate: Math.round(this.hls?.bandwidthEstimate || 0),
        bufferMs: b?.length
          ? Math.max(0, Math.round((b.end(b.length - 1) - v.currentTime) * 1000))
          : 0,
        stallCount: this.stalls,
        ...rungTelemetry(this.stream!, this.hls?.levels, this.hls?.currentLevel ?? -1),
        positionMs: Math.round(this.positionMs),
      })
      .catch((e) => {
        this.o.report("player.throughput", e);
        // The session ended unheard: another device's Move here or an admin's stop closes the player.
        if (e instanceof ApiError && e.status === 404) void this.endedBy(sessionId);
      });
    if (u?.action !== "restart" || this.adjusting || this.phase !== "playing") return;
    this.adjusting = true;
    try {
      await this.apply(u, this.paused);
    } finally {
      this.adjusting = false;
    }
  }

  /** Sends the capability groups that changed; a restart answer plays the new stream unless paused. */
  private async groups(changed: Partial<Groups>) {
    if (this.phase !== "playing") return;
    const u = await this.pb
      .groups(changed, this.positionMs, this.paused)
      .catch((e) => this.o.report("player.groups", e));
    if (u?.action !== "restart" || this.adjusting || this.phase !== "playing") return;
    this.adjusting = true;
    try {
      await this.apply(u, this.paused);
    } finally {
      this.adjusting = false;
    }
  }

  private async stalled() {
    if (this.adjusting || this.phase !== "playing") return;
    this.stalls++;
    void this.pb.stalled(this.positionMs).catch((e) => this.o.report("player.stall", e));
    await this.throughput();
  }

  private clearSource() {
    this.stopGroups?.();
    this.stopGroups = undefined;
    this.sidecarsOff?.abort();
    const library = this.hls;
    library?.destroy();
    this.hls = undefined;
    this.level = undefined;
    const v = this.video;
    if (!v) return;
    v.removeAttribute("src");
    // Without a load the element keeps a played file's decoder and request; hls.js loads itself.
    if (!library) v.load();
    dropTracks(v);
  }

  private async attach(s: Stream, atMs: number, paused = false) {
    if (this.phase === "closed") return;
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
    const viaLibrary = s.streamKind === "hls" && (await this.o.hlsViaLibrary());
    if (mine !== this.gen) return;
    if (viaLibrary) {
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
        // Kept back only as far as the longest skip back a profile can pick, so none refetches.
        backBufferLength: 60,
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
      x.on(H.Events.LEVEL_SWITCHED, (_e, d) => {
        this.level = x.levels[d.level];
        this.changed();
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
      video.addEventListener("loadedmetadata", () => mine === this.gen && this.pickAudio(), {
        once: true,
      });
    }
    this.sidecars(s);
    this.stopGroups = this.o.watchGroups?.((changed) => void this.groups(changed));
    if (!paused) this.play(video);
  }

  /** Plays v, except on the Xbox out of sight, where it stays paused and the server is told so. */
  private play(v: HTMLVideoElement) {
    if (this.o.xbox && document.visibilityState === "hidden") {
      this.pausedAt = Date.now();
      void this.pb.position(this.positionMs, true).catch(() => {});
    } else void v.play()?.catch(() => {});
  }

  /**
   * Replaces the subtitle tracks with the stream's sidecars, each added in its place once it
   * loads; one that fails is read again after each of SIDECAR_RETRY_MS, then left out.
   */
  private sidecars(s: Stream) {
    const video = this.video!;
    this.sidecarsOff?.abort();
    const off = (this.sidecarsOff = new AbortController()).signal;
    dropTracks(video);
    const placed: HTMLTrackElement[] = [];
    s.sidecars.forEach(async (sc, i) => {
      const url = serverUrl(this.o.base, sc.url);
      if (!url) return;
      const text = await this.readSidecar(url, off);
      if (text === undefined || off.aborted) return;
      const vtt = sc.format === "srt" ? srtToVtt(text) : text;
      const tr = document.createElement("track");
      tr.kind = "subtitles";
      tr.src = URL.createObjectURL(new Blob([vtt], { type: "text/vtt" }));
      tr.srclang = sc.language ?? "";
      tr.label = sc.title || (sc.language ? language(sc.language) : "Subtitles");
      tr.dataset.id = sc.trackId;
      tr.dataset.forced = String(sc.forced);
      placed[i] = tr;
      video.insertBefore(tr, placed.slice(i + 1).find(Boolean) ?? null);
      this.showTracks();
    });
  }

  /** The sidecar's text; undefined once off, or reported once its last read has failed. */
  private async readSidecar(url: string, off: AbortSignal): Promise<string | undefined> {
    for (let n = 0; ; n++) {
      try {
        return await this.o.fetchText(url);
      } catch (e) {
        if (off.aborted) return;
        if (n === SIDECAR_RETRY_MS.length) return void this.o.report("player.sidecar", e);
        await new Promise<void>((wake) => {
          const t = setTimeout(wake, SIDECAR_RETRY_MS[n]);
          off.addEventListener("abort", () => (clearTimeout(t), wake()), { once: true });
        });
        if (off.aborted) return;
      }
    }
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
    this.subtitleTracks = file.tracks.filter(
      (t) => t.kind === "subtitle" && !(t.forced ?? t.isForced),
    );
    this.fileAudio = file.tracks
      .filter((t) => t.kind === "audio")
      .sort((a, b) => a.streamIndex - b.streamIndex);
    if (this.video && this.video.readyState >= HTMLMediaElement.HAVE_METADATA) this.pickAudio();
    this.fileMs = file.durationMs;
    // A Watch together is not played here, so auto always skips.
    this.skips = new Skips(
      file.segments ?? [],
      (kind) => skipMode(this.o.skipModes?.() ?? {}, kind),
      () => false,
    );
    this.changed();
  }

  /**
   * On a file played whole, where the browser lists its audio (HTMLMediaElement.audioTracks),
   * plays the track picked, else the first in the profile's language; else the file's default
   * plays. The browser lists the file's audio in stream order; a list of another length is not
   * trusted by place, so the picked track's language stands in.
   */
  private pickAudio() {
    const list = (
      this.video as { audioTracks?: ArrayLike<{ language: string; enabled: boolean }> } | undefined
    )?.audioTracks;
    const audio = this.fileAudio;
    if (!list || !audio || this.stream?.streamKind !== "file") return;
    const tracks = Array.from(list);
    const picked = audio.findIndex((t) => t.id === this.cur.audioTrackId);
    const lang = (picked >= 0 ? audio[picked].language : this.o.audioLanguage?.())?.toLowerCase();
    const want =
      picked >= 0 && tracks.length === audio.length
        ? tracks[picked]
        : lang
          ? tracks.find((t) => t.language.toLowerCase() === lang)
          : undefined;
    if (want) for (const t of tracks) t.enabled = t === want;
  }

  /** Picks subtitles: the server sends the track's sidecar, or burns a picture-based one in. */
  async selectSubtitles(choice: SubtitleChoice) {
    if (choice === this.subtitle) return;
    const was = this.subtitle;
    this.subtitle = choice;
    this.showTracks();
    this.changed();
    const refused = await this.tracks({
      audioTrackId: this.cur.audioTrackId,
      subtitleTrackId: choice === "off" || choice === "forced" ? undefined : choice,
    });
    // The choice before stands again, unless a later pick has replaced this one.
    if (!refused || this.subtitle !== choice) return;
    this.subtitle = was;
    this.showTracks();
    this.changed();
  }

  private async fail(reason: string) {
    if (this.adjusting || this.phase !== "playing") return;
    this.adjusting = true;
    try {
      const u = await this.pb.failed(this.positionMs, reason);
      if (u) await this.apply(u, this.paused);
      else this.failed(NO_WAY);
    } catch (e) {
      this.o.report("player.failure", e);
      this.failed(cannotPlay(e));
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
      return this.failed(cannotPlay(e));
    } finally {
      this.adjusting = false;
    }
    if (this.phase === "playing") this.play(v);
  }

  /** A server answer: restart switches stream at its position, playing it unless paused. */
  private async apply(u: Update, paused = false) {
    if (this.phase === "closed") return;
    if (u.action === "restart") await this.attach(u.stream, u.stream.positionMs, paused);
    else {
      this.stream = u.stream;
      this.sidecars(u.stream);
    }
  }

  /**
   * Replaces the session's selection of tracks, answering whether that failed. A pick made while
   * another waits on its answer keeps that one's playing state, not its pause, and only the last
   * pick's answer is applied. A session found ended without this player closes it with its notice.
   */
  private async tracks(sel: Schemas["TrackSelection"]): Promise<boolean> {
    if (this.phase !== "playing") return false;
    let refused = false;
    const v = this.video!;
    const pick = (this.pick = { playing: this.pick?.playing ?? !v.paused });
    this.adjusting = true;
    v.pause();
    try {
      const u = await this.pb.tracks(sel, this.positionMs, !pick.playing);
      if (this.pick === pick) await this.apply(u, !pick.playing);
    } catch (e) {
      if (e instanceof Ended) this.notice = e.message;
      else {
        this.o.report("player.tracks", e, "Couldn’t change subtitles.");
        refused = true;
      }
    }
    if (this.pick !== pick) return refused;
    this.pick = undefined;
    this.adjusting = false;
    if (pick.playing && this.phase === "playing") this.play(v);
    this.changed();
    return refused;
  }
}

/** What the server names after cur, from its start, in cur's playlist or collection. */
const startOf = (n: Schemas["UpNext"], cur: Start): Start => ({
  itemId: n.itemId,
  positionMs: 0,
  editionId: n.editionId,
  playlistId: cur.playlistId,
  index: n.index,
  collectionId: n.collectionId ?? cur.collectionId,
});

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
