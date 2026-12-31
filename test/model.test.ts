// The app model from launch to a profile, against a fake server: what it keeps,
// what it asks the server, and which screen it moves to.
import { ok } from "@rabbit-ears/core";
import { Reporter } from "@rabbit-ears/core/report";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { API_VERSION } from "../src/shared/app/mismatch";
import { AppModel, monogram, type ClientName, type Storage } from "../src/shared/app/model";
import { findServer } from "../src/shared/app/server";
import { json } from "./support";

const BASE = "http://media.lan:8477";
const avery = { id: "0190a000-0000-7000-8000-000000000001", name: "Avery", hasPin: false };
const kit = { id: "0190a000-0000-7000-8000-000000000002", name: "Kit", hasPin: true };
const me = {
  account: { name: "Avery" },
  activeProfileId: avery.id,
  profiles: [avery, kit],
  household: { name: "Avery" },
};
const found = { base: BASE, encrypted: true, health: { version: "0.61.1", status: "ok" } } as never;

let kept: Map<string, string>;
let sent: { method: string; path: string; auth: string | null; body: string; headers: Headers }[];
let routes: Record<string, () => Response>;

const storage: Storage = {
  get: (k) => kept.get(k),
  set: (k, v) => (v === undefined ? kept.delete(k) : kept.set(k, v)),
};

async function fetch(req: Request): Promise<Response> {
  const path = new URL(req.url).pathname.replace("/api/v2", "");
  sent.push({
    method: req.method,
    path,
    auth: req.headers.get("Authorization"),
    body: req.method === "GET" ? "" : await req.text(),
    headers: req.headers,
  });
  const route = routes[`${req.method} ${path}`];
  return route ? route() : json({ error: "not found" }, 404);
}

const model = (client: ClientName = "xbox") =>
  new AppModel({ storage, reporter: new Reporter(), fetch, deviceModel: "Xbox", client });

/** An answer that never comes, as from a server that took the request and hung. */
const never = (() => new Promise(() => {})) as unknown as () => Response;

afterEach(() => vi.useRealTimers());

beforeEach(() => {
  kept = new Map();
  sent = [];
  routes = {
    "GET /me": () => json(me),
    "GET /health": () => json({ status: "ok", version: "0.61.1" }),
    "POST /auth/sign-in": () => json({ token: "device-token", me }),
    [`POST /profiles/${avery.id}/unlock`]: () => new Response(null, { status: 204 }),
    [`POST /profiles/${kit.id}/unlock`]: () => new Response(null, { status: 204 }),
    "POST /me/lock": () => new Response(null, { status: 204 }),
    "POST /auth/sign-out": () => new Response(null, { status: 204 }),
  };
});

describe("launch", () => {
  it("asks for a server when nothing is kept", async () => {
    const m = model();
    await m.start();
    expect(m.phase.kind).toBe("server");
    expect(sent).toEqual([]);
  });

  it("goes to Who's watching with the kept sign-in, sending its token", async () => {
    kept.set("server", BASE);
    kept.set("token", "kept-token");
    const m = model();
    await m.start();
    expect(m.phase.kind).toBe("who");
    expect(sent[0]).toMatchObject({ method: "GET", path: "/me", auth: "Bearer kept-token" });
    expect(m.profiles.map((p) => p.name)).toEqual(["Avery", "Kit"]);
  });

  it("goes to Who's watching on Me alone, keeping Health's answer when it comes", async () => {
    kept.set("server", BASE);
    kept.set("token", "t");
    let answer = (_: Response) => {};
    routes["GET /health"] = (() => new Promise<Response>((r) => (answer = r))) as never;
    const m = model();
    const started = m.start();
    await vi.waitFor(() => expect(m.phase.kind).toBe("who"));
    expect(m.health).toBeUndefined();
    answer(json({ status: "ok", version: "0.61.1", serverName: "Den" }));
    await started;
    await vi.waitFor(() => expect(m.health?.serverName).toBe("Den"));
    expect(sent.map((s) => s.path)).toEqual(["/me", "/health", "/me/lock"]);
  });

  describe("resuming the profile last used here", () => {
    const launch = (client: ClientName, last: string | null = avery.id) => {
      kept.set("server", BASE);
      kept.set("token", "t");
      if (last) kept.set("last-profile", last);
      return model(client);
    };
    const asked = () => sent.map((s) => `${s.method} ${s.path}`);
    const meSays = (activeProfileId: string, locked: boolean) =>
      (routes["GET /me"] = () => json({ ...me, activeProfileId, locked }));

    it("browses as the last profile the server holds unlocked here, PIN or not, with no request", async () => {
      meSays(kit.id, false);
      const m = launch("windows", kit.id);
      await m.start();
      expect(m.phase.kind).toBe("browsing");
      expect(m.profile?.id).toBe(kit.id);
      expect(asked()).toEqual(["GET /me", "GET /health"]);
    });

    it("unlocks a PIN-less last profile on a locked device and browses as it", async () => {
      meSays(avery.id, true);
      const m = launch("windows");
      await m.start();
      expect(m.phase.kind).toBe("browsing");
      expect(m.profile?.id).toBe(avery.id);
      expect(asked()).toEqual(["GET /me", "GET /health", `POST /profiles/${avery.id}/unlock`]);
    });

    it("opens Who's watching when the unlock goes unanswered, ignoring its late answer", async () => {
      vi.useFakeTimers();
      meSays(avery.id, true);
      let answer = (_: Response) => {};
      routes[`POST /profiles/${avery.id}/unlock`] = (() =>
        new Promise<Response>((r) => (answer = r))) as never;
      const m = launch("windows");
      const started = m.start();
      await vi.advanceTimersByTimeAsync(5_000);
      await started;
      expect(m.phase.kind).toBe("who");
      expect(asked()).toContain("POST /me/lock");
      answer(new Response(null, { status: 204 }));
      await vi.advanceTimersByTimeAsync(0);
      expect(m.phase.kind).toBe("who");
      expect(m.profile).toBeUndefined();
    });

    it("opens Who's watching at its PIN, asking no unlock, when the last profile has a PIN on a locked device", async () => {
      meSays(kit.id, true);
      const m = launch("windows", kit.id);
      await m.start();
      expect(m.phase).toEqual({ kind: "who", pin: kit });
      expect(asked()).not.toContain(`POST /profiles/${kit.id}/unlock`);
    });

    it("resumes on a retry as on a launch", async () => {
      const m = launch("windows", null);
      await m.start();
      expect(m.phase.kind).toBe("who");
      kept.set("last-profile", avery.id);
      await m.retry();
      expect(m.phase.kind).toBe("browsing");
      expect(m.profile?.id).toBe(avery.id);
    });

    it("opens Who's watching at its PIN when the last profile has a PIN another profile holds the device from", async () => {
      const m = launch("windows", kit.id);
      await m.start();
      expect(m.phase).toEqual({ kind: "who", pin: kit });
      expect(asked()).not.toContain(`POST /profiles/${kit.id}/unlock`);
      expect(asked()).toContain("POST /me/lock");
    });

    it("opens Who's watching when the last profile is no longer in the household", async () => {
      const m = launch("windows", "0190a000-0000-7000-8000-0000000000ff");
      await m.start();
      expect(m.phase.kind).toBe("who");
    });

    it("opens Who's watching when none was used here", async () => {
      const m = launch("windows", null);
      await m.start();
      expect(m.phase.kind).toBe("who");
    });

    it("opens Who's watching on the Xbox, which asks every launch", async () => {
      const m = launch("xbox");
      await m.start();
      expect(m.phase.kind).toBe("who");
      expect(asked()).not.toContain(`POST /profiles/${avery.id}/unlock`);
    });

    it("opens Who's watching without a PIN on the Xbox when the last profile has one", async () => {
      meSays(kit.id, true);
      const m = launch("xbox", kit.id);
      await m.start();
      expect(m.phase).toEqual({ kind: "who" });
    });

    it("opens Who's watching without a PIN when the unlock fails", async () => {
      meSays(avery.id, true);
      routes[`POST /profiles/${avery.id}/unlock`] = () => json({ message: "boom" }, 500);
      const m = launch("windows");
      await m.start();
      expect(m.phase).toEqual({ kind: "who" });
      expect(asked()).toContain("POST /me/lock");
    });

    it("signs out, not on to Who's watching, when the unlock answers unauthorized", async () => {
      meSays(avery.id, true);
      routes[`POST /profiles/${avery.id}/unlock`] = () =>
        json({ code: "unauthorized", message: "sign in required" }, 401);
      const m = launch("windows");
      await m.start();
      expect(m.phase.kind).toBe("server");
      expect(asked()).not.toContain("POST /me/lock");
    });

    it("does not resume or ask a PIN at once after a sign-in or switching profile", async () => {
      const m = launch("windows", kit.id);
      await m.signedIn(found, { token: "t", me } as never);
      expect(m.phase).toEqual({ kind: "who" });
      await m.choose(kit as never, "1234");
      await m.switchProfile();
      expect(m.phase).toEqual({ kind: "who" });
    });
  });

  it("locks the device as Who's watching opens, at launch and on a retry", async () => {
    kept.set("server", BASE);
    kept.set("token", "t");
    const m = model();
    await m.start();
    expect(m.phase.kind).toBe("who");
    expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual([
      "GET /me",
      "GET /health",
      "POST /me/lock",
    ]);
    sent = [];
    await m.retry();
    expect(m.phase.kind).toBe("who");
    expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual([
      "GET /me",
      "GET /health",
      "POST /me/lock",
    ]);
  });

  it("shows Who's watching when the lock fails", async () => {
    kept.set("server", BASE);
    kept.set("token", "t");
    routes["POST /me/lock"] = () => json({ message: "boom" }, 500);
    const m = model();
    await m.start();
    expect(m.phase.kind).toBe("who");
  });

  it("goes to Who's watching when Health can't be read", async () => {
    kept.set("server", BASE);
    kept.set("token", "t");
    routes["GET /health"] = () => json({ message: "boom" }, 500);
    const m = model();
    await m.start();
    expect(m.phase.kind).toBe("who");
    expect(m.health).toBeUndefined();
  });

  it("goes to Who's watching with the kept Me when the server doesn't answer within 5 seconds", async () => {
    vi.useFakeTimers();
    kept.set("server", BASE);
    kept.set("token", "t");
    kept.set("me", JSON.stringify(me));
    routes["GET /me"] = never;
    const m = model();
    const started = m.start();
    await vi.advanceTimersByTimeAsync(4_999);
    expect(m.phase.kind).toBe("starting");
    await vi.advanceTimersByTimeAsync(1);
    await started;
    expect(m.phase.kind).toBe("who");
    expect(m.profiles.map((p) => p.name)).toEqual(["Avery", "Kit"]);
  });

  /** A launch on the kept Me whose read of Me the server answers after 6 seconds. */
  async function slowLaunch(answer: () => Response) {
    vi.useFakeTimers();
    kept.set("server", BASE);
    kept.set("token", "t");
    kept.set("me", JSON.stringify(me));
    routes["GET /me"] = (() =>
      new Promise((r) => setTimeout(() => r(answer()), 6_000))) as unknown as () => Response;
    const m = model();
    const started = m.start();
    await vi.advanceTimersByTimeAsync(5_000);
    await started;
    expect(m.phase.kind).toBe("who");
    return m;
  }

  it("takes the server's Me and Health when Me answers after Who's watching opened on the kept one", async () => {
    const ren = { id: "0190a000-0000-7000-8000-000000000003", name: "Ren", hasPin: false };
    const m = await slowLaunch(() => json({ ...me, profiles: [avery, kit, ren] }));
    expect(m.profiles.map((p) => p.name)).toEqual(["Avery", "Kit"]);
    await vi.advanceTimersByTimeAsync(1_000);
    expect(m.profiles.map((p) => p.name)).toEqual(["Avery", "Kit", "Ren"]);
    expect(JSON.parse(kept.get("me")!).profiles).toHaveLength(3);
    expect(m.health?.version).toBe("0.61.1");
    expect(m.phase.kind).toBe("who");
  });

  it("signs out when Me answers the server's own unauthorized after Who's watching opened", async () => {
    const m = await slowLaunch(() =>
      json({ code: "unauthorized", message: "Sign in again." }, 401),
    );
    await vi.advanceTimersByTimeAsync(1_000);
    expect(m.phase.kind).toBe("server");
    expect(kept.has("token")).toBe(false);
  });

  it("keeps nothing of a late Me once signed out", async () => {
    const m = await slowLaunch(() => json(me));
    m.signOut();
    await vi.advanceTimersByTimeAsync(1_000);
    expect(m.me).toBeUndefined();
    expect(kept.has("me")).toBe(false);
    expect(sent.filter((s) => s.path === "/health")).toEqual([]);
  });

  it("asks for a server again, forgetting the sign-in, when the server no longer takes the token", async () => {
    kept.set("server", BASE);
    kept.set("token", "revoked");
    routes["GET /me"] = () => json({ code: "unauthorized", message: "Sign in again." }, 401);
    const m = model();
    await m.start();
    expect(m.phase.kind).toBe("server");
    expect(kept.has("token")).toBe(false);
  });
});

describe("the last server", () => {
  it("is empty until a sign-in", () => {
    expect(model().lastServer).toBe("");
  });

  it("stays, as the address is typed, and nothing else of the sign-in does, after signing out", async () => {
    const m = model();
    await m.signedIn(found, { token: "t", me } as never);
    expect(m.lastServer).toBe("media.lan:8477");
    m.signOut();
    expect(m.lastServer).toBe("media.lan:8477");
    expect([...kept.keys()]).toEqual(["server"]);
    expect(m.phase.kind).toBe("server");
  });

  it("finds a plain-http server at port 80 again from the address it offers", async () => {
    const m = model();
    const plain = { base: "http://media.lan", encrypted: false, health: { version: "0.61.1" } };
    await m.signedIn(plain as never, { token: "t", me } as never);
    expect(m.lastServer).toBe("media.lan:80");
    const asked: string[] = [];
    const again = await findServer(m.lastServer, async (req) => {
      asked.push(new URL(req.url).origin);
      return req.url.startsWith("http://media.lan/")
        ? json({ status: "ok", version: "0.61.1" })
        : json({ error: "not found" }, 404);
    });
    expect(again.base).toBe("http://media.lan");
    expect(asked).toEqual(["https://media.lan:80", "http://media.lan"]);
  });

  it("is not the plain-http server the person declined, which the Server field keeps", () => {
    const m = model();
    m.decline({ base: "http://media.lan", encrypted: false, health: {} } as never);
    expect(m.phase).toEqual({ kind: "server", address: "media.lan:80" });
    expect(m.serverField).toBe("media.lan:80");
    expect(m.lastServer).toBe("");
    expect(kept.size).toBe(0);
  });

  it("stays when the server no longer takes the token", async () => {
    kept.set("server", "https://media.example.com");
    kept.set("token", "revoked");
    routes["GET /me"] = () => json({ code: "unauthorized", message: "Sign in again." }, 401);
    const m = model();
    await m.start();
    expect(m.lastServer).toBe("media.example.com");
    expect(kept.has("token")).toBe(false);
  });
});

describe("finding a server", () => {
  it("asks over plain http once TLS hasn't answered within 5 seconds", async () => {
    vi.useFakeTimers();
    const asked: string[] = [];
    const found = findServer("media.lan", async (req) => {
      asked.push(new URL(req.url).origin);
      return req.url.startsWith("https:") ? never() : json({ status: "ok", version: "0.61.1" });
    });
    await vi.advanceTimersByTimeAsync(5_000);
    expect(await found).toMatchObject({ base: "http://media.lan:8477", encrypted: false });
    expect(asked).toEqual(["https://media.lan", "http://media.lan:8477"]);
  });

  it.each([{ status: "degraded" }, {}])(
    "takes a server whose Health has status %j when its version reads",
    async (status) => {
      const found = await findServer("media.lan", async () =>
        json({ ...status, version: "0.61.1" }),
      );
      expect(found).toMatchObject({ base: "https://media.lan", encrypted: true });
    },
  );

  it("finds no server when Health has no readable version", async () => {
    await expect(findServer("media.lan", async () => json({ status: "ok" }))).rejects.toThrow(
      "No Rabbit Ears server answered at media.lan.",
    );
  });
});

describe("sign-in", () => {
  it("signs in as this Xbox on the web platform and keeps the server and token", async () => {
    const m = model();
    await m.signInWithPassword(found, "avery@example.com", "correct horse battery");
    const signIn = sent.find((s) => s.path === "/auth/sign-in")!;
    expect(JSON.parse(signIn.body)).toEqual({
      email: "avery@example.com",
      password: "correct horse battery",
      deviceName: "Xbox",
      platform: "web",
    });
    expect(signIn.auth).toBeNull();
    expect(kept.get("server")).toBe(BASE);
    expect(kept.get("token")).toBe("device-token");
    expect(m.phase.kind).toBe("who");
    expect(sent.at(-1)).toMatchObject({
      method: "POST",
      path: "/me/lock",
      auth: "Bearer device-token",
    });
    // The Health the server was found by, which Who's watching names it from.
    expect(m.health).toEqual({ version: "0.61.1", status: "ok" });
    expect(sent.filter((s) => s.path === "/health")).toEqual([]);
  });

  it("names the device by the machine's own name the shell gives, keeping its model", async () => {
    const shell = globalThis as { rabbitEarsDeviceName?: string };
    try {
      for (const [given, named] of [
        [" Den Xbox ", "Den Xbox"],
        ["  ", "Xbox"],
      ]) {
        shell.rabbitEarsDeviceName = given;
        sent = [];
        await model().signInWithPassword(found, "avery@example.com", "correct horse battery");
        const signIn = sent.find((s) => s.path === "/auth/sign-in")!;
        expect(JSON.parse(signIn.body).deviceName).toBe(named);
        expect(signIn.headers.get("X-Device-Model")).toBe("Xbox");
      }
    } finally {
      delete shell.rabbitEarsDeviceName;
    }
  });

  it("asks which household when the adult is in several, and moves the device to the one picked", async () => {
    routes["PUT /me/household"] = () => json({});
    const m = model();
    const households = [
      { id: "h1", name: "Avery" },
      { id: "h2", name: "Helga" },
    ];
    await m.signedIn(found, { token: "t", me, households } as never);
    expect(m.phase).toEqual({ kind: "household", households });
    // Moving takes an unlocked device: the lock waits for Who's watching.
    expect(sent).toEqual([]);
    await m.chooseHousehold(households[1]);
    expect(JSON.parse(sent.find((s) => s.path === "/me/household")!.body)).toEqual({
      householdId: "h2",
    });
    expect(m.phase.kind).toBe("who");
    expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual([
      "PUT /me/household",
      "GET /me",
      "POST /me/lock",
    ]);
  });

  it("says a wrong email or password in words, keeping nothing", async () => {
    routes["POST /auth/sign-in"] = () =>
      json({ code: "unauthorized", message: "sign in required" }, 401);
    const m = model();
    await expect(m.signInWithPassword(found, "avery@example.com", "wrong")).rejects.toThrow(
      /^Email or password is wrong\.$/,
    );
    expect(kept.size).toBe(0);
  });

  it("says how long to wait after too many sign-ins", async () => {
    routes["POST /auth/sign-in"] = () =>
      new Response(
        JSON.stringify({
          code: "too_many_requests",
          message: "too many requests; try again later",
        }),
        { status: 429, headers: { "Content-Type": "application/json", "Retry-After": "600" } },
      );
    const m = model();
    await expect(m.signInWithPassword(found, "avery@example.com", "wrong")).rejects.toThrow(
      /^Too many attempts\. Try again in 10 minutes\.$/,
    );
  });

  const households = [
    { id: "h1", name: "Avery" },
    { id: "h2", name: "Helga" },
  ];
  /** Me of a device the server put in household. */
  const meIn = (household: string) => ({ ...me, device: { householdId: household } });

  it("keeps the device in the household it is in without asking the server", async () => {
    const m = model();
    await m.signedIn(found, { token: "t", me: meIn("h1"), households } as never);
    await m.chooseHousehold(households[0]);
    expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual(["POST /me/lock"]);
  });

  it("moves the device to the first household picked when the server put it in another", async () => {
    routes["PUT /me/household"] = () => json({});
    const m = model();
    await m.signedIn(found, { token: "t", me: meIn("h2"), households } as never);
    await m.chooseHousehold(households[0]);
    expect(JSON.parse(sent.find((s) => s.path === "/me/household")!.body)).toEqual({
      householdId: "h1",
    });
    expect(m.phase.kind).toBe("who");
  });

  it("signs a linked TV in to the household the adult approved it in, never asking which", async () => {
    routes["PUT /me/household"] = () => json({});
    const m = model();
    await m.linked(found, { token: "t", me: meIn("h2"), households } as never);
    expect(m.phase.kind).toBe("who");
    expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual(["POST /me/lock"]);
    expect(kept.get("token")).toBe("t");
  });

  it("signs out when the household choice answers the server's own unauthorized", async () => {
    routes["PUT /me/household"] = () =>
      json({ code: "unauthorized", message: "sign in required" }, 401);
    const m = model();
    await m.signedIn(found, { token: "t", me, households } as never);
    await m.chooseHousehold(households[1]);
    expect(m.phase.kind).toBe("server");
    expect([...kept.keys()]).toEqual(["server"]);
    await vi.waitFor(() => expect(sent.at(-1)?.path).toBe("/auth/sign-out"));
  });

  it("signs out when the read of Me after the household choice answers unauthorized", async () => {
    routes["PUT /me/household"] = () => json({});
    routes["GET /me"] = () => json({ code: "unauthorized", message: "sign in required" }, 401);
    const m = model();
    await m.signedIn(found, { token: "t", me, households } as never);
    await m.chooseHousehold(households[1]);
    expect(m.phase.kind).toBe("server");
    expect([...kept.keys()]).toEqual(["server"]);
  });

  it("keeps the choice showing when a proxy's 401, which has no code, refuses it", async () => {
    routes["PUT /me/household"] = () => new Response("<h1>401</h1>", { status: 401 });
    const m = model();
    await m.signedIn(found, { token: "t", me, households } as never);
    await expect(m.chooseHousehold(households[1])).rejects.toThrow();
    expect(m.phase.kind).toBe("household");
    expect(kept.get("token")).toBe("t");
  });
});

describe("profiles", () => {
  async function signedIn() {
    const m = model();
    await m.signedIn(found, { token: "t", me } as never);
    return m;
  }

  it("unlocks the profile chosen, with its PIN when it has one, and remembers it", async () => {
    const m = await signedIn();
    await m.choose(kit as never, "1234");
    const unlock = sent.find((s) => s.path === `/profiles/${kit.id}/unlock`)!;
    expect(JSON.parse(unlock.body)).toEqual({ pin: "1234" });
    expect(m.phase.kind).toBe("browsing");
    expect(m.profile?.id).toBe(kit.id);
    expect(m.lastProfile).toBe(kit.id);
  });

  it("stays on Who's watching when the server refuses the PIN", async () => {
    routes[`POST /profiles/${kit.id}/unlock`] = () =>
      json({ error: "wrong pin", code: "pin_incorrect" }, 403);
    const m = await signedIn();
    await expect(m.choose(kit as never, "0000")).rejects.toThrow();
    expect(m.phase.kind).toBe("who");
    expect(m.profile).toBeUndefined();
  });

  it("signs out when the unlock answers the server's own unauthorized", async () => {
    routes[`POST /profiles/${avery.id}/unlock`] = () =>
      json({ code: "unauthorized", message: "sign in required" }, 401);
    const m = await signedIn();
    await m.choose(avery as never);
    expect(m.phase.kind).toBe("server");
    expect(m.profile).toBeUndefined();
    expect([...kept.keys()]).toEqual(["server"]);
    await vi.waitFor(() => expect(sent.at(-1)?.path).toBe("/auth/sign-out"));
  });

  it("stays on Who's watching when a proxy's 401, which has no code, refuses the unlock", async () => {
    routes[`POST /profiles/${avery.id}/unlock`] = () =>
      new Response("<h1>401</h1>", { status: 401 });
    const m = await signedIn();
    await expect(m.choose(avery as never)).rejects.toThrow();
    expect(m.phase.kind).toBe("who");
    expect(kept.get("token")).toBe("t");
  });

  it("unlocks a profile only once the lock Who's watching sent is answered", async () => {
    let answer = (_: Response) => {};
    routes["POST /me/lock"] = (() => new Promise((r) => (answer = r))) as never;
    const m = model();
    const signed = m.signedIn(found, { token: "t", me } as never);
    expect(m.phase.kind).toBe("who");
    const chosen = m.choose(avery as never);
    await vi.waitFor(() => expect(sent.at(-1)?.path).toBe("/me/lock"));
    await new Promise((r) => setTimeout(r, 10));
    expect(sent.at(-1)?.path).toBe("/me/lock");
    answer(new Response(null, { status: 204 }));
    await Promise.all([signed, chosen]);
    expect(sent.at(-1)?.path).toBe(`/profiles/${avery.id}/unlock`);
    expect(m.phase.kind).toBe("browsing");
  });

  it("locks the device when switching profiles, then reads the household's profiles again", async () => {
    const m = await signedIn();
    await m.choose(avery as never);
    sent = [];
    const ren = { id: "0190a000-0000-7000-8000-000000000003", name: "Ren", hasPin: false };
    routes["GET /me"] = () => json({ ...me, profiles: [{ ...avery, hasPin: true }, kit, ren] });
    await m.switchProfile();
    expect(m.phase.kind).toBe("who");
    expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual(["POST /me/lock", "GET /me"]);
    expect(m.profiles.map((p) => [p.name, p.hasPin])).toEqual([
      ["Avery", true],
      ["Kit", true],
      ["Ren", false],
    ]);
  });

  it("keeps the profiles shown and reports when Me can't be read again at Who's watching", async () => {
    const reporter = new Reporter();
    const m = new AppModel({ storage, reporter, fetch, deviceModel: "Xbox", client: "xbox" });
    await m.signedIn(found, { token: "t", me } as never);
    await m.choose(avery as never);
    routes["GET /me"] = () => json({ message: "boom" }, 503);
    await m.switchProfile();
    expect(m.phase.kind).toBe("who");
    expect(m.profiles.map((p) => p.name)).toEqual(["Avery", "Kit"]);
    expect(reporter.recent.map((r) => r.context)).toEqual(["who.me"]);
    routes["GET /me"] = () => json({ ...me, profiles: [{ id: 7 }] });
    await m.switchProfile();
    expect(m.profiles.map((p) => p.name)).toEqual(["Avery", "Kit"]);
    expect(reporter.recent.map((r) => r.context)).toEqual(["who.me", "who.me"]);
  });

  it("tells every screen to read again when Me read again flips the active profile's hideKidsContent, and not otherwise", async () => {
    const m = await signedIn();
    await m.choose(avery as never);
    const heard: unknown[][] = [];
    m.onChange((changes) => heard.push(changes));
    const reread = (profiles: object[]) => {
      routes["GET /me"] = () => json({ ...me, profiles });
      return m.rereadMe("live.me");
    };
    await reread([{ ...avery, hideKidsContent: true }, kit]);
    expect(heard).toEqual([[]]);
    await reread([{ ...avery, hideKidsContent: true, color: "red" }, kit]);
    await reread([
      { ...avery, hideKidsContent: true },
      { ...kit, hideKidsContent: false },
    ]);
    expect(heard).toEqual([[]]);
    await reread([{ ...avery, hideKidsContent: false }, kit]);
    expect(heard).toEqual([[], []]);
    await reread([avery, kit]);
    expect(heard).toEqual([[], []]);
    await reread([{ ...kit, hideKidsContent: true }]);
    expect(heard).toEqual([[], []]);
  });

  it("keeps nothing of Me read again at Who's watching once signed out", async () => {
    const m = await signedIn();
    let answer = (_: Response) => {};
    routes["GET /me"] = (() => new Promise((r) => (answer = r))) as unknown as () => Response;
    const switched = m.switchProfile();
    await vi.waitFor(() => expect(sent.at(-1)?.path).toBe("/me"));
    m.signOut();
    answer(json(me));
    await switched;
    expect(m.me).toBeUndefined();
    expect(kept.has("me")).toBe(false);
  });

  it("signs out when Me read again at Who's watching answers the server's own unauthorized", async () => {
    const m = await signedIn();
    await m.choose(avery as never);
    routes["GET /me"] = () => json({ code: "unauthorized", message: "sign in required" }, 401);
    await m.switchProfile();
    expect(m.phase.kind).toBe("server");
    expect([...kept.keys()]).toEqual(["server"]);
  });

  it("signs out on the server and forgets the sign-in", async () => {
    const m = await signedIn();
    await m.choose(avery as never);
    await m.signOut();
    expect([...kept.keys()]).toEqual(["server"]);
    expect(m.phase.kind).toBe("server");
    await vi.waitFor(() =>
      expect(sent.at(-1)).toMatchObject({
        method: "POST",
        path: "/auth/sign-out",
        auth: "Bearer t",
      }),
    );
  });

  it("signs out here at once, without waiting on the server", async () => {
    routes["POST /auth/sign-out"] = never;
    const m = await signedIn();
    m.signOut();
    expect([...kept.keys()]).toEqual(["server"]);
    expect(m.phase.kind).toBe("server");
    expect(m.me).toBeUndefined();
  });

  /** What a signed-in read of Me throws once the server answers it with answer. */
  const failedRead = (m: AppModel, answer: () => Response) => {
    routes["GET /me"] = answer;
    return ok(m.api.GET("/me")).then(
      () => expect.unreachable(),
      (e: unknown) => e,
    );
  };

  it("signs out when a read fails with the server's own unauthorized, telling nothing", async () => {
    const reporter = new Reporter();
    const m = new AppModel({ storage, reporter, fetch, deviceModel: "Xbox", client: "xbox" });
    await m.signedIn(found, { token: "t", me } as never);
    await m.choose(avery as never);
    const e = await failedRead(m, () =>
      json({ code: "unauthorized", message: "sign in required" }, 401),
    );
    m.fail("home.load", e, "Couldn’t play it.");
    expect(m.phase.kind).toBe("server");
    expect([...kept.keys()]).toEqual(["server"]);
    expect(m.notice).toBeUndefined();
    expect(reporter.recent).toEqual([]);
    await vi.waitFor(() => expect(sent.at(-1)?.path).toBe("/auth/sign-out"));
    // Signed out already: another failed read signs out no more.
    m.fail("library.load", e);
    expect(sent.filter((s) => s.path === "/auth/sign-out")).toHaveLength(1);
  });

  it("opens Who's watching once, telling nothing, when reads fail because the device was locked", async () => {
    const reporter = new Reporter();
    const m = new AppModel({ storage, reporter, fetch, deviceModel: "Xbox", client: "xbox" });
    await m.signedIn(found, { token: "t", me } as never);
    await m.choose(avery as never);
    const e = await failedRead(m, () =>
      json({ code: "device_locked", message: "pick a profile" }, 403),
    );
    routes["GET /me"] = () => json(me);
    sent = [];
    m.fail("home.load", e, "Couldn’t play it.");
    m.fail("library.load", e);
    expect(m.phase.kind).toBe("who");
    expect(m.profile).toBeUndefined();
    await vi.waitFor(() => expect(sent.map((s) => s.path)).toEqual(["/me/lock", "/me"]));
    expect(m.notice).toBeUndefined();
    expect(reporter.recent).toEqual([]);
    expect(kept.get("token")).toBe("t");
    // At Who's watching already: a late failed read locks no more.
    m.fail("title.load", e);
    await new Promise((r) => setTimeout(r, 10));
    expect(sent.map((s) => s.path)).toEqual(["/me/lock", "/me"]);
  });

  it("keeps the sign-in when a read fails with a proxy's 401, which has no code", async () => {
    const m = await signedIn();
    await m.choose(avery as never);
    const e = await failedRead(m, () => new Response("<h1>401</h1>", { status: 401 }));
    m.fail("home.load", e, "Couldn’t play it.");
    expect(m.phase.kind).toBe("browsing");
    expect(kept.get("token")).toBe("t");
    expect(m.notice).toBe("Couldn’t play it.");
  });
});

describe("requests", () => {
  it.each(["xbox", "windows"] as const)(
    "name the %s client and the server release it is built for, and the API's the app's version",
    async (client) => {
      kept.set("server", BASE);
      kept.set("token", "t");
      const m = model(client);
      await m.start();
      await m.mismatch(BASE);
      await findServer("media.lan:8477", m.fetch);
      expect(sent.map((s) => `${s.method} ${s.path}`)).toEqual([
        "GET /me",
        "GET /health",
        "POST /me/lock",
        "GET /health",
        "GET /health",
      ]);
      for (const { headers } of sent) {
        expect(headers.get("X-Client-Name")).toBe(client);
        expect(headers.get("X-Client-Api-Version")).toBe(API_VERSION);
      }
      expect(sent[0].headers.get("X-Client-Version")).toBe(__APP_VERSION__);
    },
  );
});

describe("monogram", () => {
  it("is a plain name's first letter, uppercased", () => {
    expect(monogram("avery")).toBe("A");
  });

  it("keeps an emoji whole", () => {
    expect(monogram("😀 Dad")).toBe("😀");
  });

  it("keeps a ZWJ emoji sequence whole", () => {
    expect(monogram("👨‍👩‍👧 Family")).toBe("👨‍👩‍👧");
  });

  it("is empty for an empty name", () => {
    expect(monogram("")).toBe("");
  });
});
