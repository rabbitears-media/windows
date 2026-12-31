// The app from launch to sign-out: which server, the device's sign-in, the
// household's profiles and the active profile. Screens read its state and call
// its methods; it knows no screen. Every read goes to the server's API, as the
// web and Roku clients do; nothing is kept but the sign-in.
import {
  API_BASE,
  ApiError,
  createApi,
  ok,
  serverUrl,
  tooMany,
  type Api,
  type Schemas,
  type ServerUrl,
} from "@rabbit-ears/core";
import type { ViewerCtx } from "@rabbit-ears/core/data";
import { householdLabel } from "@rabbit-ears/core/format";
import type { Reporter } from "@rabbit-ears/core/report";
import { shareSignIn, shellDeviceName } from "../platform/host";
import { PLATFORM } from "./link";
import {
  API_VERSION,
  checked,
  deviceLocked,
  host,
  leastMe,
  patiently,
  refusedOwn,
  serverMismatch,
  unauthorized,
  usableMe,
  usableSignIn,
  type Mismatch,
} from "./mismatch";
import type { Found } from "./server";

/** Strings kept across launches. */
export interface Storage {
  get(key: string): string | undefined;
  /** Forgets key when value is undefined. */
  set(key: string, value?: string): void;
}

export type Phase =
  | { kind: "starting" }
  /** address: what the Server field starts at when the person declined plain http there. */
  | { kind: "server"; address?: string }
  /** The server answered only plain http, which the person must accept. */
  | { kind: "unencrypted"; found: Found }
  | { kind: "sign-in"; found: Found }
  /** A password sign-in of an adult in several households: which one this device is in. */
  | { kind: "household"; households: Schemas["HouseholdChoice"][] }
  /** pin: the profile last used here, whose PIN the desktop's launch asks for at once. */
  | { kind: "who"; pin?: Profile }
  | { kind: "browsing" }
  /** The server answered the launch with what this build can't use; the sign-in is kept. */
  | { kind: "mismatched"; mismatch: Mismatch };

/** A base as the Server field reads it. */
function address(base: string): string {
  const shown = host(base);
  // A plain-http base without a port was typed with :80, which the address check reads as that port.
  return base.startsWith("http:") && !/:\d+$/.test(shown) ? `${shown}:80` : shown;
}

export type Profile = Schemas["Account"];

const graphemes = new Intl.Segmenter();

/** A profile's avatar letter: the name's first grapheme, so an emoji is never cut. */
export const monogram = (name: string): string =>
  ([...graphemes.segment(name)][0]?.segment ?? "").toUpperCase();

/** What the PIN prompt says of a refused choose. */
export function pinError(e: unknown): string {
  if (e instanceof ApiError && e.code === "pin_locked")
    return "Too many tries. Try again in 15 minutes.";
  if (e instanceof ApiError && e.status === 403) return "Wrong PIN.";
  return e instanceof Error ? e.message : String(e);
}

/**
 * A refused password sign-in as the person reads it: its only 401 is a wrong
 * email or password, and a 429 says how long to wait; else as it came.
 */
const signInRefusal = (e: unknown) =>
  e instanceof ApiError && e.status === 401
    ? new Error("Email or password is wrong.")
    : e instanceof ApiError && e.status === 429
      ? new Error(tooMany(e))
      : e;

/**
 * A title whose watch state changed, here or on another device: a movie or
 * episode played, or a title marked watched or unwatched. showId is an
 * episode's or season's show.
 */
export interface Change {
  id: string;
  showId?: string;
  /** The session of it another device took with Move here. */
  moved?: string;
  /** The session of it that ended, here or on another device. */
  ended?: string;
}

/** Which of the server's clients this app is, by the spec's `device` security scheme. */
export type ClientName = "windows" | "xbox";

export interface ModelOptions {
  storage: Storage;
  reporter: Reporter;
  fetch?: (req: Request) => Promise<Response>;
  deviceModel: string;
  client: ClientName;
}

const KEYS = { base: "server", token: "token", me: "me", lastProfile: "last-profile" };

export class AppModel {
  phase: Phase = { kind: "starting" };
  base: string | undefined;
  me: Schemas["Me"] | undefined;
  /** The server's Health, from sign-in or once launch has it. */
  health: Schemas["Health"] | undefined;
  profile: Profile | undefined;
  /** The last line the person should read, until shown. */
  notice: string | undefined;
  private token: string | undefined;
  private client: Api | undefined;
  private listeners = new Set<() => void>();
  private watchers = new Set<(changes: Change[]) => void>();
  /** The lock Who's watching last sent; an unlock waits for it, as a lock answered after would undo it. */
  private locking: Promise<unknown> = Promise.resolve();

  constructor(private o: ModelOptions) {}

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  /** Calls listener with each batch of changes announced; an empty batch says anything shown may have changed. */
  onChange(listener: (changes: Change[]) => void): () => void {
    this.watchers.add(listener);
    return () => this.watchers.delete(listener);
  }

  /** Tells the screens of changes, so each reads again only what they name; with none, all it shows. */
  announce(...changes: Change[]) {
    this.watchers.forEach((l) => l(changes));
  }

  /** The signed-in client. */
  get api(): Api {
    if (!this.client) throw new Error("Not signed in.");
    return this.client;
  }

  /** What the core package's reads as the active profile take. */
  get viewer(): ViewerCtx {
    if (!this.profile) throw new Error("No profile is active.");
    return { api: this.api, profile: this.profile, health: this.health };
  }

  /** The household's profiles Who's watching offers. */
  get profiles(): Profile[] {
    return (this.me?.profiles ?? []).filter((p) => !p.pending && !p.revokedAt);
  }

  /** How a sentence names the device's household: its own name, else its owner's household. */
  get householdLabel(): string {
    return householdLabel(this.me?.household, this.me?.account?.name ?? "");
  }

  get reporter(): Reporter {
    return this.o.reporter;
  }

  /** A stream or image path the server gives, on the server's origin; none for one off it. */
  url(path: string | undefined | null): ServerUrl | undefined {
    return serverUrl(this.base, path);
  }

  /** The device's fetch, which images are read through with the device's token. */
  get fetch(): (req: Request) => Promise<Response> {
    return (req) => this.send(req);
  }

  /** What the server names this device in its device list: the machine's own name, else its model. */
  get deviceName(): string {
    return shellDeviceName() ?? this.o.deviceModel;
  }

  /** The device's token, for the image reads the API client does not make. */
  get bearer(): string | undefined {
    return this.token;
  }

  /** The server last signed in to, as the Server field reads it; empty before a first sign-in. */
  get lastServer(): string {
    const base = this.o.storage.get(KEYS.base);
    return base ? address(base) : "";
  }

  /** What the Server field starts at: the address just declined, else the last server. */
  get serverField(): string {
    return (this.phase.kind === "server" && this.phase.address) || this.lastServer;
  }

  /** Picks up the kept sign-in: the last profile or Who's watching when there is one, else the server. */
  async start() {
    const base = this.o.storage.get(KEYS.base);
    const token = this.o.storage.get(KEYS.token);
    const me = this.o.storage.get(KEYS.me);
    if (!base || !token) return this.go({ kind: "server" });
    this.connect(base, token);
    if (me) this.me = JSON.parse(me);
    await this.refreshMe();
    await this.finishLaunch();
  }

  /** Asks the server again from a mismatch, going on as a launch does once its Me can be used. */
  async retry() {
    this.go({ kind: "starting" });
    await this.refreshMe();
    await this.finishLaunch();
  }

  /**
   * The mismatch the server at base names now, by refusal when it refused
   * this build as too old, else by its Health; none when Health gives no
   * answer.
   */
  mismatch(base: string, refusal?: unknown): Promise<Mismatch | undefined> {
    return serverMismatch(this.fetch, base, refusal);
  }

  /** A server found: plain http waits for the person to accept it. */
  chose(found: Found) {
    this.go(found.encrypted ? { kind: "sign-in", found } : { kind: "unencrypted", found });
  }

  /** The person's no to plain http: back to the Server field, the address kept and nothing stored. */
  decline(found: Found) {
    this.go({ kind: "server", address: address(found.base) });
  }

  accept(found: Found) {
    this.go({ kind: "sign-in", found });
  }

  /** The anonymous client for sign-in at found. */
  anonymous(found: Found): Api {
    return createApi({
      baseUrl: found.base + API_BASE,
      fetch: this.o.reporter.wrap(this.fetch),
      identity: this.identity,
    });
  }

  async signInWithPassword(found: Found, email: string, password: string) {
    const result = await checked(
      () =>
        ok(
          this.anonymous(found).POST("/auth/sign-in", {
            body: { email, password, deviceName: this.deviceName, platform: PLATFORM },
          }),
        ),
      usableSignIn,
      (refusal) => this.mismatch(found.base, refusal),
    ).catch((e) => {
      throw signInRefusal(e);
    });
    await this.signedIn(found, result);
  }

  /** Keeps the device's token and household, and opens Who's watching. */
  async signedIn(found: Found, result: Schemas["SignInResult"]) {
    this.o.storage.set(KEYS.base, found.base);
    this.o.storage.set(KEYS.token, result.token);
    this.health = found.health;
    this.connect(found.base, result.token);
    this.keepMe(result.me);
    const households = result.households ?? [];
    if (households.length > 1) return this.go({ kind: "household", households });
    await this.showWho();
  }

  /** A TV an adult linked: in the household they approved it in, which it never asks again. */
  linked(found: Found, result: Schemas["SignInResult"]) {
    return this.signedIn(found, { ...result, households: undefined });
  }

  /** Puts the device in the household picked; a refusal leaves the choice showing. */
  async chooseHousehold(choice: Schemas["HouseholdChoice"]) {
    if (this.phase.kind !== "household") return;
    if (choice.id !== this.me?.device?.householdId) {
      try {
        await ok(this.api.PUT("/me/household", { body: { householdId: choice.id } }));
        this.keepMe(
          await checked(
            () => ok(this.api.GET("/me")),
            usableMe,
            (refusal) => this.mismatch(this.base!, refusal),
          ),
        );
      } catch (e) {
        return this.signOutOrThrow(e);
      }
    }
    await this.showWho();
  }

  /** The profile Who's watching offers first: the last one chosen here. */
  get lastProfile(): string | undefined {
    return this.o.storage.get(KEYS.lastProfile);
  }

  /** Makes profile the server's active one; the server checks the PIN. */
  async choose(profile: Profile, pin?: string) {
    try {
      await this.unlock(profile, pin);
    } catch (e) {
      return this.signOutOrThrow(e);
    }
    this.browseAs(profile);
  }

  private async unlock(profile: Profile, pin?: string) {
    await this.locking;
    await ok(
      this.api.POST("/profiles/{profileId}/unlock", {
        params: { path: { profileId: profile.id } },
        body: pin ? { pin } : {},
      }),
    );
  }

  private browseAs(profile: Profile) {
    this.o.storage.set(KEYS.lastProfile, profile.id);
    this.profile = profile;
    this.go({ kind: "browsing" });
  }

  /**
   * Back to Who's watching, the device locked there, with the household's
   * profiles read again; a read that fails keeps those shown.
   */
  async switchProfile() {
    this.profile = undefined;
    const api = this.api;
    await this.showWho();
    await this.rereadMe("who.me", api);
  }

  /**
   * The household's profiles and the active one's preferences read again,
   * as another device left them; a read that fails, or a Me without the
   * active profile, keeps the profile as it was.
   */
  async rereadMe(context: string, api = this.api) {
    try {
      const me = await ok(api.GET("/me"));
      // Signed out meanwhile: nothing of it is kept.
      if (this.client !== api) return;
      if (!usableMe(me)) throw new Error("Me has no profile that can be used.");
      this.keepMe(me);
    } catch (e) {
      this.fail(context, e);
    }
  }

  /** Signs out here at once, then on the server, whose answer nothing waits on. */
  signOut() {
    const api = this.client;
    const token = this.token;
    // The server's address stays, for the Server field to offer again.
    for (const key of [KEYS.token, KEYS.me, KEYS.lastProfile]) this.o.storage.set(key);
    this.client = undefined;
    this.token = undefined;
    shareSignIn();
    this.me = undefined;
    this.profile = undefined;
    this.go({ kind: "server" });
    // Its own Authorization: the client's token is already forgotten.
    if (api)
      ok(api.POST("/auth/sign-out", { headers: { Authorization: `Bearer ${token}` } })).catch(
        () => {},
      );
  }

  /**
   * Reports e, and shows message when given. The server's own unauthorized,
   * a device it no longer knows, signs out instead; a proxy's 401 does not.
   * A device the server locked opens Who's watching instead, once: the
   * reads already sent fail the same way, which is no fault to report.
   */
  fail(context: string, e: unknown, message?: string) {
    if (unauthorized(e) && this.client) return this.signOut();
    if (deviceLocked(e)) {
      if (this.phase.kind === "browsing") void this.switchProfile();
      return;
    }
    this.o.reporter.report(context, e);
    if (message) this.tell(message);
  }

  /**
   * Once a launch has its Me, the desktop browses as the profile last used here while it is still in
   * the household, as the Mac and the web do: at once when the server still holds it unlocked here,
   * PIN or not, else after unlocking it when it has no PIN, else at Who's watching asking its PIN.
   * Else, and on the Xbox, Who's watching.
   * An unlock that answers after the launch's patience changes nothing.
   */
  private async finishLaunch() {
    if (!this.client || this.phase.kind !== "starting") return;
    const last = this.profiles.find((p) => p.id === this.lastProfile);
    if (this.o.client === "windows" && last) {
      if (!this.me?.locked && this.me?.activeProfileId === last.id) return this.browseAs(last);
      if (!last.hasPin) {
        try {
          await patiently(this.unlock(last));
          if (this.phase.kind === "starting") return this.browseAs(last);
        } catch (e) {
          if (unauthorized(e) && this.client) return this.signOut();
          // Else on to Who's watching, which asks again.
        }
      }
    }
    if (this.client && this.phase.kind === "starting")
      await this.showWho(this.o.client === "windows" && last?.hasPin ? last : undefined);
  }

  /** Opens Who's watching and locks the device there; a lock that fails leaves the device as it was. */
  private async showWho(pin?: Profile) {
    this.go({ kind: "who", pin });
    await (this.locking = ok(this.api.POST("/me/lock")).catch(() => {}));
  }

  /** Signs out on the server's own unauthorized, a device it no longer knows; else throws e. */
  private signOutOrThrow(e: unknown) {
    if (unauthorized(e) && this.client) return this.signOut();
    throw e;
  }

  tell(message: string | undefined) {
    this.notice = message;
    this.changed();
  }

  private connect(base: string, token: string) {
    this.base = base;
    this.token = token;
    shareSignIn(base, token);
    this.client = createApi({
      baseUrl: base + API_BASE,
      fetch: this.o.reporter.wrap(this.fetch),
      tokens: { get: () => this.token },
      identity: this.identity,
    });
  }

  private identity = () => ({ clientVersion: __APP_VERSION__, deviceModel: this.o.deviceModel });

  private send(req: Request): Promise<Response> {
    req.headers.set("X-Client-Name", this.o.client);
    req.headers.set("X-Client-Api-Version", API_VERSION);
    return this.o.fetch ? this.o.fetch(req) : globalThis.fetch(req);
  }

  /**
   * The household as the server has it now; out of reach or slow to answer, as kept. Only the
   * server's own unauthorized signs out; a proxy's 401 does not. A Me that
   * can't be used, or the server's own refusal, is a mismatch when the
   * server's Health names one, else as out of reach. Health is asked for
   * after a usable Me, without waiting on it. A Me that answers after the
   * launch's patience is taken when it comes, unless signed out meanwhile.
   */
  private async refreshMe() {
    const api = this.api;
    const read = ok(api.GET("/me"));
    let me: unknown;
    let refusal: unknown;
    try {
      me = await patiently(read);
    } catch (e) {
      if (unauthorized(e)) return this.signOut();
      if (!refusedOwn(e) && !(e instanceof SyntaxError)) {
        read.then(
          (late) => this.client === api && usableMe(late) && this.tookMe(late),
          (late) => this.client === api && unauthorized(late) && this.signOut(),
        );
        return;
      }
      refusal = e;
    }
    if (!usableMe(me)) {
      const mismatch = await this.mismatch(this.base!, refusal);
      if (mismatch) this.go({ kind: "mismatched", mismatch });
      return;
    }
    this.tookMe(me);
  }

  /** Keeps the launch's Me, then asks for Health without waiting on it. */
  private tookMe(me: Schemas["Me"]) {
    this.keepMe(me);
    ok(this.api.GET("/health")).then(
      (health) => {
        this.health = health;
        this.changed();
      },
      // Kept as it was.
      () => {},
    );
  }

  /** Keeps what launch needs of me, reporting each part of it that can't be read. */
  private keepMe(full: Schemas["Me"]) {
    const me = leastMe(full) ?? full;
    if (me.profiles.length < full.profiles.length)
      this.o.reporter.report("me.profiles", new Error("A profile in Me could not be read."));
    if (typeof full.account?.name !== "string")
      this.o.reporter.report("me.account", new Error("The account in Me has no name."));
    this.me = me;
    const hid = !!this.profile?.hideKidsContent;
    const active = me.profiles?.find((p) => p.id === this.profile?.id);
    if (active) this.profile = active;
    this.o.storage.set(KEYS.me, JSON.stringify(me));
    this.changed();
    // What the server lists follows hideKidsContent, so every screen reads again.
    if (active && !!active.hideKidsContent !== hid) this.announce();
  }

  private go(phase: Phase) {
    this.phase = phase;
    this.changed();
  }

  private changed() {
    this.listeners.forEach((l) => l());
  }
}
