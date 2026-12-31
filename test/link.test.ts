import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { linkAddress, linkStatus, runLink, type LinkState } from "../src/shared/app/link";
import { fakeServer, json, notFound } from "./support";

const EXPIRES = "2026-12-25T00:10:00Z";

/** A server that hands out link n on the nth POST and answers each poll of a link with poll(n). */
function linking(poll: (n: number) => Response) {
  let made = 0;
  const server = fakeServer({
    "POST /device-links": () => {
      made++;
      return {
        id: `l${made}`,
        code: `CODE-000${made}`,
        link: "/link",
        expiresAt: EXPIRES,
        pollToken: `t${made}`,
      };
    },
    "GET /device-links/l1": () => poll(1),
    "GET /device-links/l2": () => poll(2),
  });
  return server;
}

/** Runs a link through `sleeps` polls, or until it ends, then stops it, and gives the states it told. */
async function run(server: ReturnType<typeof fakeServer>, sleeps: number) {
  const states: LinkState[] = [];
  let slept = 0;
  let done!: () => void;
  const settled = new Promise<void>((r) => (done = r));
  const stop = runLink({
    api: server.api,
    base: "http://s",
    deviceName: "Xbox",
    mismatch: async () => undefined,
    onState: (s) => {
      states.push(s);
      if (s.kind !== "starting" && s.kind !== "waiting") done();
    },
    sleep: () => {
      if (++slept <= sleeps) return Promise.resolve();
      done();
      return new Promise(() => {});
    },
  });
  await settled;
  stop();
  return states;
}

const codes = (states: LinkState[]) =>
  states.flatMap((s) => (s.kind === "waiting" ? [s.link.code] : []));

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime("2026-12-25T00:00:00Z");
});

afterEach(() => vi.useRealTimers());

describe("linking with a code", () => {
  it("asks for a new link when the old one answers 404, as after its hand-over was lost", async () => {
    const server = linking((n) =>
      n === 1 ? notFound() : json({ status: "pending", expiresAt: EXPIRES }),
    );
    const states = await run(server, 3);
    expect(server.to("/device-links")).toHaveLength(2);
    expect(codes(states)).toEqual(["CODE-0001", "CODE-0002"]);
    expect(states.at(-1)).toMatchObject({ kind: "waiting", link: { id: "l2" } });
  });

  it("keeps waiting on the same link through a server error", async () => {
    const server = linking(() => json({ code: "internal", message: "internal error" }, 500));
    const states = await run(server, 3);
    expect(server.to("/device-links")).toHaveLength(1);
    expect(server.to("/device-links/l1")).toHaveLength(3);
    expect(codes(states)).toEqual(["CODE-0001"]);
  });

  it("stops waiting once the code has expired, while the server can't be reached", async () => {
    const server = linking(() => json({ code: "internal", message: "internal error" }, 500));
    vi.setSystemTime("2026-12-25T00:10:06Z");
    const states = await run(server, 3);
    expect(server.to("/device-links/l1")).toHaveLength(1);
    expect(states.at(-1)).toEqual({ kind: "expired" });
  });

  it("says how long to wait when the server refuses a code for too many", async () => {
    const server = fakeServer({
      "POST /device-links": () =>
        new Response(
          JSON.stringify({
            code: "too_many_requests",
            message: "too many requests; try again later",
          }),
          { status: 429, headers: { "Content-Type": "application/json", "Retry-After": "61" } },
        ),
    });
    const states = await run(server, 0);
    expect(states.at(-1)).toEqual({
      kind: "failed",
      message: "Too many attempts. Try again in 2 minutes.",
    });
  });
});

describe("linkStatus", () => {
  const waiting = { kind: "waiting" } as LinkState;
  it("counts down a waiting code in minutes and seconds, then hours", () => {
    expect(linkStatus(waiting, 65.7)).toBe("Waiting for approval. This code expires in 1:05.");
    expect(linkStatus(waiting, 3_725)).toBe("Waiting for approval. This code expires in 1:02:05.");
    expect(linkStatus(waiting, 0)).toBe("This code expired.");
  });
});

describe("linkAddress", () => {
  it("shows the server without its scheme, trailing slash and default port", () => {
    expect(linkAddress("https://media.example.com")).toBe("media.example.com/link");
    expect(linkAddress("http://media.lan:8477")).toBe("media.lan:8477/link");
    expect(linkAddress("https://media.example.com:443/", undefined)).toBe("media.example.com/link");
    expect(linkAddress("http://media.lan:8477", "https://tv.example.com/")).toBe(
      "tv.example.com/link",
    );
  });
});
