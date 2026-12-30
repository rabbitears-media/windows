// A server and this build at different versions: an answer this build can't
// use names the server's version, by its Health, apart from no answer at all.
import { Reporter } from "@rabbit-ears/core/report";
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { beforeEach, describe, expect, it } from "vitest";
import { runLink, type LinkState } from "../src/shared/app/link";
import {
  API_VERSION,
  FLOOR_VERSION,
  mismatchDetail,
  mismatchTitle,
  precedes,
} from "../src/shared/app/mismatch";
import { AppModel, type Storage } from "../src/shared/app/model";

const BASE = "http://media.lan:8477";
const HOST = "media.lan:8477";
const BEHIND = "0.51.0";
const NEWER = "0.99.0";

const avery = { id: "0190a000-0000-7000-8000-000000000001", name: "Avery", kind: "adult" };
const me = (o: object = {}) => ({
  device: { id: "0190a000-0000-7000-8000-000000000009", name: "Xbox", platform: "web" },
  account: { id: avery.id, name: "Avery" },
  activeProfileId: avery.id,
  profiles: [{ ...avery, hasPin: false, pending: false }],
  requests: false,
  gravatar: false,
  ...o,
});
const found = { base: BASE, encrypted: true, health: { version: API_VERSION, status: "ok" } };

type Route = () => Response | Promise<Response>;
let kept: Map<string, string>;
let routes: Record<string, Route>;
let asked: string[];
/** Answers a request in the server's place, as no network or a proxy does; undefined passes it on. */
let instead: ((path: string) => Promise<Response> | undefined) | undefined;

const storage: Storage = {
  get: (k) => kept.get(k),
  set: (k, v) => (v === undefined ? kept.delete(k) : kept.set(k, v)),
};
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const own = (status: number, code: string) => () => json({ code, message: `The ${code}.` }, status);
const health = (version: unknown) => () => json({ status: "ok", version });
const page = (status: number) =>
  Promise.resolve(
    new Response("<html>Sign in</html>", { status, headers: { "Content-Type": "text/html" } }),
  );
const noAnswer = () => Promise.reject(new TypeError("Failed to fetch"));

async function fetch(req: Request): Promise<Response> {
  const path = new URL(req.url).pathname.replace(/^\/api\/v\d+/, "");
  asked.push(path);
  const other = instead?.(path);
  if (other) return other;
  const route = routes[`${req.method} ${path}`];
  return route ? route() : json({ code: "not_found", message: "No route." }, 404);
}

let reporter: Reporter;
const model = () => new AppModel({ storage, reporter, fetch, deviceModel: "Xbox", client: "xbox" });
/** The mismatch the model's phase shows. */
const shown = (m: AppModel) => {
  if (m.phase.kind !== "mismatched") throw new Error(`Showing ${m.phase.kind}.`);
  return m.phase.mismatch;
};
const healthAsked = () => asked.filter((p) => p === "/health").length;

/** A launch with this device signed in, as kept from a usable Me, against the server as it answers now. */
async function launch() {
  kept.set("server", BASE);
  kept.set("token", "t");
  kept.set("me", JSON.stringify(me()));
  const m = model();
  await m.start();
  return m;
}

beforeEach(() => {
  kept = new Map();
  asked = [];
  reporter = new Reporter();
  instead = undefined;
  routes = {
    "GET /me": () => json(me()),
    "GET /health": health(API_VERSION),
    "POST /auth/sign-out": () => new Response(null, { status: 204 }),
  };
});

describe("the versions", () => {
  it("built for is the core package's", () => {
    const core = JSON.parse(
      readFileSync(join(process.cwd(), "node_modules/@rabbit-ears/core/package.json"), "utf8"),
    ) as { version: string };
    expect(API_VERSION).toBe(core.version);
  });

  it("the floor is no newer than built for", () => {
    expect(precedes(API_VERSION, FLOOR_VERSION)).toBe(false);
  });
});

describe("a launch", () => {
  it("a server older than the floor whose Me can’t be used needs an update, keeping the sign-in", async () => {
    routes["GET /me"] = () => json({ activeProfileId: avery.id });
    routes["GET /health"] = health(BEHIND);
    const m = await launch();
    expect(m.phase).toEqual({
      kind: "mismatched",
      mismatch: { kind: "server-behind", host: HOST, server: BEHIND },
    });
    expect(mismatchTitle(shown(m))).toBe("This server needs an update");
    expect(mismatchDetail(shown(m))).toBe(
      `${HOST} runs Rabbit Ears 0.51.0. This app needs 0.52.0 or later.`,
    );
    expect(kept.get("token")).toBe("t");
    expect(kept.get("server")).toBe(BASE);
  });

  it("the server’s own refusal from a server too old needs an update too", async () => {
    routes["GET /me"] = own(404, "not_found");
    routes["GET /health"] = health(BEHIND);
    const m = await launch();
    expect(m.phase).toEqual({
      kind: "mismatched",
      mismatch: { kind: "server-behind", host: HOST, server: BEHIND },
    });
  });

  it.each([
    ["a Me whose profiles can’t be used", () => json(me({ profiles: [{ id: avery.id }] }))],
    ["an empty Me", () => json({})],
    ["the server’s own refusal", own(400, "bad_request")],
    ["the server’s own forbidden", own(403, "forbidden")],
  ])("%s from a server not too old is a mismatch naming both versions", async (_n, answer) => {
    routes["GET /me"] = answer;
    routes["GET /health"] = health(NEWER);
    const m = await launch();
    expect(m.phase).toEqual({
      kind: "mismatched",
      mismatch: { kind: "differs", host: HOST, server: NEWER },
    });
    expect(mismatchDetail(shown(m))).toBe(
      `${HOST} runs Rabbit Ears 0.99.0; this app was built for ${API_VERSION}. Update whichever is older.`,
    );
    expect(kept.get("token")).toBe("t");
  });

  it("the server’s refusal of this build as too old says the app needs an update, keeping the sign-in", async () => {
    routes["GET /me"] = own(426, "client_too_old");
    const m = await launch();
    expect(m.phase).toEqual({
      kind: "mismatched",
      mismatch: { kind: "client-behind", host: HOST },
    });
    expect(mismatchTitle(shown(m))).toBe("This app needs an update");
    expect(mismatchDetail(shown(m))).toBe(
      `${HOST} no longer supports this version. Update Rabbit Ears to continue.`,
    );
    expect(kept.get("token")).toBe("t");
    expect(asked).not.toContain("/auth/sign-out");
  });

  it("a Me with a profile or account name that can’t be read goes on without it, reporting it once", async () => {
    const broken = me({
      account: { id: avery.id },
      profiles: [
        { ...avery, hasPin: false, pending: false },
        { id: "x", name: 7 },
      ],
    });
    routes["GET /me"] = () => json(broken);
    const m = await launch();
    expect(m.phase).toEqual({ kind: "who" });
    expect(m.profiles.map((p) => p.name)).toEqual(["Avery"]);
    expect(m.householdLabel).toBeTypeOf("string");
    await m.retry();
    expect(reporter.recent.map((e) => e.context).sort()).toEqual(["me.account", "me.profiles"]);
    expect(asked.filter((p) => p === "/client-errors")).toHaveLength(1);
    expect(kept.get("token")).toBe("t");
  });

  it("a server at the floor whose Me can’t be used doesn’t match", async () => {
    routes["GET /me"] = () => json({});
    routes["GET /health"] = health(FLOOR_VERSION);
    const m = await launch();
    expect(m.phase).toMatchObject({ mismatch: { kind: "differs", server: FLOOR_VERSION } });
  });

  it("a success that isn’t JSON is a mismatch", async () => {
    routes["GET /me"] = () =>
      new Response('{"device":', { headers: { "Content-Type": "application/json" } });
    routes["GET /health"] = health(NEWER);
    const m = await launch();
    expect(m.phase).toEqual({
      kind: "mismatched",
      mismatch: { kind: "differs", host: HOST, server: NEWER },
    });
  });

  it("a Health that answers but can’t be read is a mismatch naming no version", async () => {
    routes["GET /me"] = () => json({});
    routes["GET /health"] = () => json({ status: "ok" });
    const m = await launch();
    expect(m.phase).toEqual({ kind: "mismatched", mismatch: { kind: "differs", host: HOST } });
    expect(mismatchDetail(shown(m))).toBe(
      `${HOST} runs a Rabbit Ears this app can’t read; this app was built for ${API_VERSION}. Update whichever is older.`,
    );
  });

  it.each([
    ["no answer", () => noAnswer()],
    ["a 5xx page", (p: string) => (p === "/me" ? page(503) : undefined)],
    [
      "a 5xx in the server’s own format",
      (p: string) => (p === "/me" ? own(503, "internal")() : undefined),
    ],
    ["a proxy’s 401", (p: string) => (p === "/me" ? page(401) : undefined)],
    ["a proxy’s 403", (p: string) => (p === "/me" ? page(403) : undefined)],
    [
      "a Me that can’t be used, then no answer from Health",
      (p: string) =>
        p === "/me" ? Promise.resolve(json({})) : p === "/health" ? noAnswer() : undefined,
    ],
    [
      "a Me that can’t be used, then a 5xx from Health",
      (p: string) =>
        p === "/me" ? Promise.resolve(json({})) : p === "/health" ? page(502) : undefined,
    ],
  ])("%s keeps the sign-in and goes on as out of reach", async (_n, answer) => {
    instead = (p) => (answer as (p: string) => Promise<Response> | undefined)(p);
    const m = await launch();
    expect(m.phase).toEqual({ kind: "who" });
    expect(kept.get("token")).toBe("t");
    expect(m.me).toEqual(me());
    expect(asked).not.toContain("/auth/sign-out");
  });

  it("a 5xx asks no Health of a mismatch", async () => {
    routes["GET /me"] = own(503, "internal");
    await launch();
    expect(healthAsked()).toBe(0);
  });

  it("a usable Me asks Health only for the version it reports, and the launch goes on", async () => {
    const m = await launch();
    expect(m.phase).toEqual({ kind: "who" });
    expect(healthAsked()).toBe(1);
  });

  it("the server’s own unauthorized signs out", async () => {
    routes["GET /me"] = own(401, "unauthorized");
    const m = await launch();
    expect(m.phase).toEqual({ kind: "server" });
    expect(kept.get("token")).toBeUndefined();
    expect(healthAsked()).toBe(0);
  });

  it("Try again goes on once the server’s Me can be used, and Sign out signs out", async () => {
    routes["GET /me"] = () => json({});
    const m = await launch();
    expect(m.phase.kind).toBe("mismatched");
    await m.retry();
    expect(m.phase.kind).toBe("mismatched");
    routes["GET /me"] = () => json(me());
    await m.retry();
    expect(m.phase).toEqual({ kind: "who" });
    routes["GET /me"] = () => json({});
    await m.retry();
    await m.signOut();
    expect(m.phase).toEqual({ kind: "server" });
    expect(kept.get("token")).toBeUndefined();
  });

  it("a Me without skipSegments, as from a server before 0.60.0, is kept as off", async () => {
    const older: Record<string, unknown> = me();
    expect(older).not.toHaveProperty("skipSegments");
    routes["GET /me"] = () => json(older);
    routes["GET /health"] = health("0.59.1");
    const m = await launch();
    expect(m.phase).toEqual({ kind: "who" });
    expect(m.me).toEqual(older);
    expect(!!m.me?.skipSegments).toBe(false);
  });

  it("fields and values a newer server adds are passed by", async () => {
    const newer = me({
      futureField: { nested: true },
      device: { id: "d", name: "Xbox", platform: "hologram" },
      profiles: [{ ...avery, kind: "teen", mood: "sunny", introSkip: "warp" }],
    });
    routes["GET /me"] = () => json(newer);
    routes["GET /health"] = health(NEWER);
    const m = await launch();
    expect(m.phase).toEqual({ kind: "who" });
    expect(m.me).toEqual(newer);
    expect(m.profiles.map((p) => p.name)).toEqual(["Avery"]);
    expect(healthAsked()).toBe(1);
  });
});

describe("choosing a household", () => {
  it("a Me that can’t be used after the move says what to update, keeping the Me it had", async () => {
    routes["PUT /me/household"] = () => json({});
    routes["GET /me"] = () => json({});
    routes["GET /health"] = health(BEHIND);
    const m = model();
    const households = [
      { id: "h1", name: "Avery" },
      { id: "h2", name: "Helga" },
    ];
    await m.signedIn(found as never, { token: "t", me: me(), households } as never);
    await expect(m.chooseHousehold(households[1])).rejects.toThrow(
      `This server needs an update. ${HOST} runs Rabbit Ears 0.51.0. This app needs 0.52.0 or later.`,
    );
    expect(m.me).toEqual(me());
    expect(m.phase.kind).toBe("household");
  });
});

describe("a password sign-in", () => {
  const signIn = (m: AppModel) => m.signInWithPassword(found as never, "a@example.com", "secret");

  it("a result from a server too old says so, and keeps nothing", async () => {
    routes["POST /auth/sign-in"] = () => json({ token: "new", me: { activeProfileId: avery.id } });
    routes["GET /health"] = health(BEHIND);
    const m = model();
    await expect(signIn(m)).rejects.toThrow(
      `This server needs an update. ${HOST} runs Rabbit Ears 0.51.0. This app needs 0.52.0 or later.`,
    );
    expect(kept.get("token")).toBeUndefined();
  });

  it("a result that can’t be used from a newer server names both versions", async () => {
    routes["POST /auth/sign-in"] = () => json({ me: me() });
    routes["GET /health"] = health(NEWER);
    await expect(signIn(model())).rejects.toThrow(
      `This app and the server don’t match. ${HOST} runs Rabbit Ears 0.99.0; this app was built for ${API_VERSION}. Update whichever is older.`,
    );
  });

  it("the server’s refusal of this build as too old says the app needs an update", async () => {
    routes["POST /auth/sign-in"] = own(426, "client_too_old");
    await expect(signIn(model())).rejects.toThrow(
      `This app needs an update. ${HOST} no longer supports this version. Update Rabbit Ears to continue.`,
    );
    expect(kept.get("token")).toBeUndefined();
  });

  it("a result with a profile that can’t be read signs in without it", async () => {
    routes["POST /auth/sign-in"] = () =>
      json({ token: "new", me: me({ profiles: [avery, { id: "x" }] }) });
    const m = model();
    await signIn(m);
    expect(kept.get("token")).toBe("new");
    expect(m.profiles.map((p) => p.name)).toEqual(["Avery"]);
  });

  it("a wrong password says so in the server’s words, asking no Health", async () => {
    routes["POST /auth/sign-in"] = () =>
      json({ code: "unauthorized", message: "The email or password is wrong." }, 401);
    await expect(signIn(model())).rejects.toThrow("The email or password is wrong.");
    expect(healthAsked()).toBe(0);
  });

  it("no answer is no answer", async () => {
    instead = noAnswer;
    await expect(signIn(model())).rejects.toThrow(TypeError);
  });

  it("a result that can’t be used, then no answer from Health, could not be read", async () => {
    routes["POST /auth/sign-in"] = () => json({});
    instead = (p) => (p === "/health" ? noAnswer() : undefined);
    await expect(signIn(model())).rejects.toThrow("The server’s answer couldn’t be read.");
  });

  it("a usable result signs in, asking no Health", async () => {
    routes["POST /auth/sign-in"] = () => json({ token: "new", me: me() });
    const m = model();
    await signIn(m);
    expect(kept.get("token")).toBe("new");
    expect(healthAsked()).toBe(0);
  });
});

describe("a link", () => {
  const LINK = "0190a000-0000-7000-8000-000000000005";
  const created = {
    id: LINK,
    code: "ABCD-EFGH",
    link: "/link?code=ABCD-EFGH",
    // A code that may still be approved: one past its expiry is no longer polled through no answer.
    expiresAt: new Date(Date.now() + 600_000).toISOString(),
    pollToken: "p",
  };
  /** The states a link goes through until it ends. */
  const states = (m: AppModel) =>
    new Promise<LinkState[]>((done) => {
      const seen: LinkState[] = [];
      const end = runLink({
        api: m.anonymous(found as never),
        base: BASE,
        deviceName: "Xbox",
        sleep: async () => {},
        mismatch: (refusal) => m.mismatch(BASE, refusal),
        onState: (s) => {
          seen.push(s);
          if (s.kind === "approved" || s.kind === "failed") {
            end();
            done(seen);
          }
        },
      });
    });

  it("a code that can’t be used from a newer server names both versions", async () => {
    routes["POST /device-links"] = () => json({ id: LINK }, 201);
    routes["GET /health"] = health(NEWER);
    const seen = await states(model());
    expect(seen.at(-1)).toEqual({
      kind: "failed",
      message: `This app and the server don’t match. ${HOST} runs Rabbit Ears 0.99.0; this app was built for ${API_VERSION}. Update whichever is older.`,
    });
  });

  it("the server’s refusal of this build as too old says the app needs an update", async () => {
    routes["POST /device-links"] = own(426, "client_too_old");
    const seen = await states(model());
    expect(seen.at(-1)).toEqual({
      kind: "failed",
      message: `This app needs an update. ${HOST} no longer supports this version. Update Rabbit Ears to continue.`,
    });
  });

  it("an approval that can’t be used from a server too old says so", async () => {
    routes["POST /device-links"] = () => json(created, 201);
    routes[`GET /device-links/${LINK}`] = () =>
      json({ status: "approved", expiresAt: created.expiresAt, signIn: { token: "x", me: {} } });
    routes["GET /health"] = health(BEHIND);
    const seen = await states(model());
    expect(seen.at(-1)).toEqual({
      kind: "failed",
      message: `This server needs an update. ${HOST} runs Rabbit Ears 0.51.0. This app needs 0.52.0 or later.`,
    });
  });

  it("a status a newer server adds keeps it waiting, and no answer too", async () => {
    let polls = 0;
    let dropped = false;
    routes["POST /device-links"] = () => json(created, 201);
    routes[`GET /device-links/${LINK}`] = () =>
      ++polls < 3
        ? json({ status: "paused", expiresAt: created.expiresAt, extra: 1 })
        : json({
            status: "approved",
            expiresAt: created.expiresAt,
            signIn: { token: "x", me: me() },
          });
    instead = (p) =>
      p.startsWith("/device-links/") && !dropped ? ((dropped = true), noAnswer()) : undefined;
    const seen = await states(model());
    expect(seen.map((s) => s.kind)).toEqual(["starting", "waiting", "approved"]);
    expect(healthAsked()).toBe(0);
  });
});
