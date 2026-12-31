// One playback session against the server: starts it with the current
// snapshot, reports position, changes tracks, walks the plan on failure and
// ends it. The player drives it; nothing here touches the document.
import { ApiError, ok, type Api, type Schemas } from "@rabbit-ears/core";
import type { Stream } from "@rabbit-ears/core/quality";
import type { Groups, Snapshot } from "./capabilities";

export type Update = Schemas["PlaybackUpdate"];

export interface StartOptions {
  profileId: string;
  itemId: string;
  /** Absent resumes from the profile's watch state; 0 starts from the beginning. */
  positionMs?: number;
  snapshot: () => Promise<Snapshot>;
  audioTrackId?: string;
  subtitleTrackId?: string;
  /** Absent plays the default edition. */
  editionId?: string;
  /** The playlist it plays in, at row index of its play order. */
  playlistId?: string;
  index?: number;
  /** The collection it plays in; not with playlistId. */
  collectionId?: string;
}

/** How often a playing player reports its throughput, as well as on every stall. */
export const THROUGHPUT_MS = 10_000;

/**
 * A pause at least this long reports before playing on: the server ends a session 30 minutes
 * after its last report, and a pause sends none after its own.
 */
export const LONG_PAUSE_MS = 20 * 60_000;

const at = (ms: number) => Math.max(0, Math.round(ms));

/** The session ended without this player, as its message tells the viewer. */
export class Ended extends Error {}

export class Playback {
  stream!: Stream;
  // Set by starting again after the server ended the session; an answer from the new one clears it.
  private again = false;
  // Set by end: nothing starts again after it.
  private closed = false;
  // The latest start, which end waits for so that it ends the session that start brings.
  private starting: Promise<unknown> | undefined;
  private ending: Promise<void> | undefined;

  constructor(
    private api: Api,
    private o: StartOptions,
  ) {}

  /** Starts the session, at positionMs when given, else where the options say. */
  start(positionMs?: number): Promise<Stream> {
    return (this.starting = this.create(positionMs));
  }

  private async create(positionMs?: number): Promise<Stream> {
    const o = this.o;
    const position = positionMs ?? o.positionMs;
    this.stream = await ok(
      this.api.POST("/playback/sessions", {
        body: {
          profileId: o.profileId,
          itemId: o.itemId,
          editionId: o.editionId,
          playlistId: o.playlistId,
          index: o.playlistId ? o.index : undefined,
          collectionId: o.playlistId ? undefined : o.collectionId,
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

  /** The telemetry report; restart when Auto fell to its floor rung or rose off it. */
  async throughput(t: Schemas["ThroughputTelemetry"]): Promise<Update> {
    return this.take(
      await ok(
        this.api.PUT("/playback/sessions/{sessionId}/throughput", { ...this.path, body: t }),
      ),
    );
  }

  async stalled(positionMs: number) {
    await ok(
      this.api.POST("/playback/sessions/{sessionId}/events", {
        ...this.path,
        body: { kind: "stall", positionMs: at(positionMs) },
      }),
    );
  }

  /**
   * Reports positionMs before playing on after a pause the session may not have outlived, or
   * before a change: one the server ended starts again there, unless another device took it
   * with Move here or the server's admin stopped it. A report that cannot reach the server goes on.
   */
  async resume(positionMs: number, paused = false): Promise<Update | undefined> {
    const status = await this.position(positionMs, paused).catch(() => undefined);
    return status === 404 && !this.again ? this.restart(positionMs) : undefined;
  }

  /**
   * Sends only the groups that changed, after a report of positionMs, since a group update carries
   * none: a session the server ended starts again there, with every group read afresh.
   */
  async groups(
    c: Partial<Groups>,
    positionMs: number,
    paused = false,
  ): Promise<Update | undefined> {
    const again = await this.resume(positionMs, paused);
    if (again) return again;
    let last: Update | undefined;
    // A restart answer stands whatever the later groups answer.
    const send = (u: Update) => {
      last = this.take(last?.action === "restart" ? { ...u, action: "restart" } : u);
    };
    if (c.display)
      send(
        await ok(
          this.api.PUT("/playback/sessions/{sessionId}/display", { ...this.path, body: c.display }),
        ),
      );
    if (c.audioRoute)
      send(
        await ok(
          this.api.PUT("/playback/sessions/{sessionId}/audio-route", {
            ...this.path,
            body: c.audioRoute,
          }),
        ),
      );
    if (c.network)
      send(
        await ok(
          this.api.PUT("/playback/sessions/{sessionId}/network", { ...this.path, body: c.network }),
        ),
      );
    return last;
  }

  /**
   * The pick replaces the session's whole selection, and a session started again keeps it. A pick
   * that fails leaves the selection before it, unless a later pick has replaced it meanwhile.
   */
  async tracks(
    sel: Schemas["TrackSelection"],
    positionMs: number,
    paused = false,
  ): Promise<Update> {
    const o = this.o;
    const was = { audioTrackId: o.audioTrackId, subtitleTrackId: o.subtitleTrackId };
    o.audioTrackId = sel.audioTrackId;
    o.subtitleTrackId = sel.subtitleTrackId;
    try {
      return (
        (await this.resume(positionMs, paused)) ??
        this.take(
          await ok(
            this.api.PUT("/playback/sessions/{sessionId}/tracks", { ...this.path, body: sel }),
          ),
        )
      );
    } catch (e) {
      if (o.audioTrackId === sel.audioTrackId && o.subtitleTrackId === sel.subtitleTrackId)
        Object.assign(o, was);
      throw e;
    }
  }

  /**
   * A client failure marks this entry bad; undefined when the plan has no entry left. A session
   * the server ended starts again at positionMs, once until the new one answers, unless another
   * device took it with Move here or the server's admin stopped it: that throws its notice.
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

  /**
   * What the viewer is told of the session's end: where another device took it with Move here, or
   * that the server's admin stopped it; none for any other end, or when the server can't say.
   */
  notice(): Promise<string | undefined> {
    return ok(this.api.GET("/playback/sessions/{sessionId}", this.path)).then(
      (s) =>
        s.movedToDeviceName
          ? `Moved to ${s.movedToDeviceName}`
          : s.endReason === "admin"
            ? `Stopped by the server’s admin${s.endMessage ? `: ${s.endMessage}` : "."}`
            : undefined,
      () => undefined,
    );
  }

  private async restart(positionMs: number): Promise<Update | undefined> {
    // A session another device took with Move here, or the server's admin stopped, is not started again.
    const notice = await this.notice();
    if (notice) throw new Ended(notice);
    if (this.closed) return undefined;
    this.again = true;
    const stream = await this.start(at(positionMs));
    // Ended while the server was starting it again: that end ends the new session.
    if (this.closed) return undefined;
    return { action: "restart", stream };
  }

  /**
   * Ends the session once a start in flight has answered, recording positionMs as its final
   * position when given. Nothing starts again after; a later call waits for the first's end.
   */
  end(positionMs?: number): Promise<void> {
    this.closed = true;
    return (this.ending ??= this.finish(positionMs));
  }

  private async finish(positionMs?: number) {
    await this.starting?.catch(() => {});
    const id = this.stream?.sessionId;
    if (!id) return;
    const query = positionMs === undefined ? {} : { positionMs: at(positionMs) };
    await this.api.DELETE("/playback/sessions/{sessionId}", {
      params: { path: { sessionId: id }, query },
    });
  }
}

/** SRT to WebVTT, since <track> reads only the latter. */
export const srtToVtt = (srt: string) =>
  "WEBVTT\n\n" + srt.replace(/\r/g, "").replace(/(\d\d:\d\d:\d\d),(\d{3})/g, "$1.$2");
