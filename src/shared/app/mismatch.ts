// A server that answered, but with what this build can't use, named by the
// version its Health gives. It is told apart from no answer at all: a
// mismatch keeps the sign-in and says which side to update. What each
// usable check requires is what the app reads of that answer without a
// check of its own; every other field defaults when absent, and fields and
// values a newer server adds are passed by.
import { API_BASE, ApiError, createApi, ok, type Schemas } from "@rabbit-ears/core";

/** The server API this build is written against: the core package's version, which a unit test holds it to. */
export const API_VERSION = "0.61.1";

/**
 * The oldest server this build works with. Before it the server opens no
 * stream path to another origin, so the page, served from the shell's own
 * origin, cannot load video at all; and it takes the collection a title
 * plays in, which sessions and Up next send, from 0.49.0.
 */
export const FLOOR_VERSION = "0.52.0";

/** How long a request whose answer the person waits on is given: a launch's, a server check's, a mismatch's. */
const PATIENCE = 5_000;

/** answer, or a rejection once PATIENCE has passed without it; the request itself goes on. */
export function patiently<T>(answer: Promise<T>): Promise<T> {
  let timer: ReturnType<typeof setTimeout> | undefined;
  return Promise.race([
    answer,
    new Promise<never>((_, reject) => {
      timer = setTimeout(() => reject(new Error("No answer came in time.")), PATIENCE);
    }),
  ]).finally(() => clearTimeout(timer));
}

export type Mismatch =
  /** The server is older than FLOOR_VERSION. */
  | { kind: "server-behind"; host: string; server: string }
  /** The server is not too old, yet its answers don't read; no server is a Health that did not read either. */
  | { kind: "differs"; host: string; server?: string }
  /** The server refused this build as older than it supports. */
  | { kind: "client-behind"; host: string };

export function mismatchTitle(m: Mismatch): string {
  if (m.kind === "client-behind") return "This app needs an update";
  return m.kind === "server-behind"
    ? "This server needs an update"
    : "This app and the server don’t match";
}

export function mismatchDetail(m: Mismatch): string {
  if (m.kind === "client-behind")
    return `${m.host} no longer supports this version. Update Rabbit Ears to continue.`;
  if (m.kind === "server-behind")
    return `${m.host} runs Rabbit Ears ${m.server}. This app needs ${FLOOR_VERSION} or later.`;
  const runs = m.server ? `runs Rabbit Ears ${m.server}` : "runs a Rabbit Ears this app can’t read";
  return `${m.host} ${runs}; this app was built for ${API_VERSION}. Update whichever is older.`;
}

export class MismatchError extends Error {
  constructor(readonly mismatch: Mismatch) {
    super(`${mismatchTitle(mismatch)}. ${mismatchDetail(mismatch)}`);
  }
}

/** An answer that can't be used, from a server whose Health then gave no answer. */
class Unreadable extends Error {
  constructor() {
    super("The server’s answer couldn’t be read.");
  }
}

/** The server at base as a person reads it: without its scheme. */
export const host = (base: string) => base.replace(/^https?:\/\//, "");

/** Whether version is older than floor, part by part; a version that ends where another goes on is the older. */
export function precedes(version: string, floor: string): boolean {
  const a = numbers(version);
  const b = numbers(floor);
  for (let i = 0; i < Math.min(a.length, b.length); i++) if (a[i] !== b[i]) return a[i] < b[i];
  return a.length < b.length;
}

const numbers = (v: string) => v.split(".").map((p) => parseInt(p, 10) || 0);

/** The server's refusal of this build as older than it supports. */
const clientTooOld = (e: unknown) =>
  e instanceof ApiError && e.status === 426 && e.code === "client_too_old";

/**
 * The mismatch the server at base names now: client-behind for a refusal of
 * this build as too old, else by the version its Health gives; none when
 * Health gets no answer, or answers an error status.
 */
export async function serverMismatch(
  fetch: (req: Request) => Promise<Response>,
  base: string,
  refusal?: unknown,
): Promise<Mismatch | undefined> {
  if (clientTooOld(refusal)) return { kind: "client-behind", host: host(base) };
  let version: unknown;
  try {
    const api = createApi({ baseUrl: base + API_BASE, fetch });
    const health = await patiently(ok(api.GET("/health")));
    version = (health as { version?: unknown } | undefined)?.version;
  } catch (e) {
    return e instanceof SyntaxError ? { kind: "differs", host: host(base) } : undefined;
  }
  if (typeof version !== "string") return { kind: "differs", host: host(base) };
  return precedes(version, FLOOR_VERSION)
    ? { kind: "server-behind", host: host(base), server: version }
    : { kind: "differs", host: host(base), server: version };
}

/** The server's own unauthorized, in its error format; a proxy's 401 page has no code. */
export const unauthorized = (e: unknown) => e instanceof ApiError && e.code === "unauthorized";

/** The server's answer to all but a few operations on a device locked at Who's watching. */
export const deviceLocked = (e: unknown) => e instanceof ApiError && e.code === "device_locked";

/**
 * The server's own refusal, in its error format, that a launch's read takes
 * as a mismatch: below 500, and neither unauthorized nor internal.
 */
export function refusedOwn(e: unknown): boolean {
  return (
    e instanceof ApiError &&
    !!e.code &&
    e.status < 500 &&
    e.code !== "unauthorized" &&
    e.code !== "internal"
  );
}

/**
 * call's answer when usable; else the mismatch the server names, else
 * Unreadable. A refusal of this build as too old throws its mismatch; any
 * other refusal, which says why in its own words, and no answer throw as
 * they came.
 */
export async function checked<T>(
  call: () => Promise<unknown>,
  usable: (answer: unknown) => answer is T,
  mismatch: (refusal?: unknown) => Promise<Mismatch | undefined>,
): Promise<T> {
  let answer: unknown;
  try {
    answer = await call();
  } catch (e) {
    if (clientTooOld(e)) {
      const m = await mismatch(e);
      throw m ? new MismatchError(m) : e;
    }
    // A success whose body is not JSON.
    if (!(e instanceof SyntaxError)) throw e;
  }
  if (usable(answer)) return answer;
  const m = await mismatch();
  throw m ? new MismatchError(m) : new Unreadable();
}

const text = (v: unknown): v is string => typeof v === "string";
const object = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null;

const usableProfile = (p: unknown) => object(p) && text(p.id) && text(p.name);

/**
 * me as far as a launch or a sign-in needs it: its profiles that can be
 * used, each other one left out; none when it has profiles and none can be.
 */
export function leastMe(me: unknown): Schemas["Me"] | undefined {
  if (!object(me) || !Array.isArray(me.profiles)) return undefined;
  const profiles = me.profiles.filter(usableProfile);
  if (me.profiles.length && !profiles.length) return undefined;
  return { ...me, profiles } as Schemas["Me"];
}

export const usableMe = (me: unknown): me is Schemas["Me"] => leastMe(me) !== undefined;

export function usableSignIn(result: unknown): result is Schemas["SignInResult"] {
  return (
    object(result) &&
    text(result.token) &&
    usableMe(result.me) &&
    (result.households === undefined ||
      (Array.isArray(result.households) &&
        result.households.every((h) => object(h) && text(h.id) && text(h.name))))
  );
}

export function usableLink(link: unknown): link is Schemas["DeviceLinkCreated"] {
  return (
    object(link) && text(link.id) && text(link.code) && text(link.pollToken) && text(link.expiresAt)
  );
}

/** A poll whose status is any text: one a newer server adds keeps the link waiting. */
export function usablePoll(poll: unknown): poll is Schemas["DeviceLinkPoll"] {
  return (
    object(poll) && text(poll.status) && (poll.signIn === undefined || usableSignIn(poll.signIn))
  );
}
