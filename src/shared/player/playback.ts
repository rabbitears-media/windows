// One playback session against the server: starts it with the current
// snapshot, reports position, changes tracks, walks the plan on failure and
// ends it. The player drives it; nothing here touches the document.
import { ApiError, ok, type Api, type Schemas } from "@rabbit-ears/core";
import type { Stream } from "@rabbit-ears/core/quality";
import type { Snapshot } from "./capabilities";

export type Update = Schemas["PlaybackUpdate"];

export interface StartOptions {
  profileId: string;
  itemId: string;
  /** Absent resumes from the profile's watch state; 0 starts from the beginning. */
  positionMs?: number;
  snapshot: () => Promise<Snapshot>;
  audioTrackId?: string;
  subtitleTrackId?: string;
}

/** How often a playing player reports its position, as the web client does. */
export const REPORT_MS = 5000;

/**
 * A pause at least this long reports before playing on: the server ends a session 30 minutes
 * after its last report, and a pause sends none after its own.
 */
export const LONG_PAUSE_MS = 20 * 60_000;

const at = (ms: number) => Math.max(0, Math.round(ms));

export class Playback {
  stream!: Stream;
  // Set by starting again after the server ended the session; an answer from the new one clears it.
  private again = false;

  constructor(
    private api: Api,
    private o: StartOptions,
  ) {}

  /** Starts the session, at positionMs when given, else where the options say. */
  async start(positionMs?: number): Promise<Stream> {
    const o = this.o;
    const position = positionMs ?? o.positionMs;
    this.stream = await ok(
      this.api.POST("/playback/sessions", {
        body: {
          profileId: o.profileId,
          itemId: o.itemId,
          audioTrackId: o.audioTrackId,
          subtitleTrackId: o.subtitleTrackId,
          ...(position === undefined ? {} : { positionMs: at(position) }),
          snapshot: await o.snapshot(),
        },
      }),
    );
    return this.stream;
  }

  private get path() {
    return { params: { path: { sessionId: this.stream.sessionId } } };
  }

  private take(u: Update): Update {
    this.stream = u.stream;
    return u;
  }

  /** Answers the status: 404 once the server has ended the session. */
  async position(positionMs: number, paused = false, keepalive = false): Promise<number> {
    const { response } = await this.api.PUT("/playback/sessions/{sessionId}/position", {
      ...this.path,
      body: { positionMs: at(positionMs), paused },
      keepalive,
    });
    if (response.ok) this.again = false;
    return response.status;
  }

  /**
   * Reports positionMs before playing on after a pause the session may not have outlived, or
   * before a change: one the server ended starts again there. A report that cannot reach the
   * server goes on.
   */
  async resume(positionMs: number): Promise<Update | undefined> {
    const status = await this.position(positionMs).catch(() => undefined);
    return status === 404 && !this.again ? this.restart(positionMs) : undefined;
  }

  /** The pick replaces the session's whole selection, and a session started again keeps it. */
  async tracks(sel: Schemas["TrackSelection"], positionMs: number): Promise<Update> {
    this.o.audioTrackId = sel.audioTrackId;
    this.o.subtitleTrackId = sel.subtitleTrackId;
    return (
      (await this.resume(positionMs)) ??
      this.take(
        await ok(
          this.api.PUT("/playback/sessions/{sessionId}/tracks", { ...this.path, body: sel }),
        ),
      )
    );
  }

  /**
   * A client failure marks this entry bad; undefined when the plan has no entry left. A session
   * the server ended starts again at positionMs, once until the new one answers.
   */
  async failed(positionMs: number, reason: string): Promise<Update | undefined> {
    try {
      return this.take(
        await ok(
          this.api.POST("/playback/sessions/{sessionId}/events", {
            ...this.path,
            body: {
              kind: "client_failure",
              positionMs: at(positionMs),
              reason: reason.slice(0, 500),
            },
          }),
        ),
      );
    } catch (e) {
      if (e instanceof ApiError && e.status === 409) return undefined;
      if (!(e instanceof ApiError) || e.status !== 404 || this.again) throw e;
      return this.restart(positionMs);
    }
  }

  private async restart(positionMs: number): Promise<Update> {
    this.again = true;
    return { action: "restart", stream: await this.start(at(positionMs)) };
  }

  /** Ends the session, recording positionMs as its final position when given. */
  async end(positionMs?: number, keepalive = false) {
    if (!this.stream) return;
    const query = positionMs === undefined ? {} : { positionMs: at(positionMs) };
    await this.api.DELETE("/playback/sessions/{sessionId}", {
      params: { path: { sessionId: this.stream.sessionId }, query },
      keepalive,
    });
  }
}

/** SRT to WebVTT, since <track> reads only the latter. */
export const srtToVtt = (srt: string) =>
  "WEBVTT\n\n" + srt.replace(/\r/g, "").replace(/(\d\d:\d\d:\d\d),(\d{3})/g, "$1.$2");
