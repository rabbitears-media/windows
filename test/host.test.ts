import { Reporter } from "@rabbit-ears/core/report";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AppModel } from "../src/shared/app/model";
import {
  answerShellClosing,
  bridgeFetch,
  closeWithWindow,
  fromBase64,
  keepAwake,
  toBase64,
  type FetchMessage,
  type FetchReply,
  type WebView,
} from "../src/shared/platform/host";
import { fakeServer } from "./support";

/** A shell that answers each request with what answer returns. */
function shell(answer: (m: FetchMessage) => Omit<FetchReply, "type" | "id">) {
  const sent: FetchMessage[] = [];
  let listener: ((e: { data: unknown }) => void) | undefined;
  const view: WebView = {
    addEventListener: (_, l) => (listener = l),
    postMessage: (m) => {
      const message = m as FetchMessage;
      sent.push(message);
      queueMicrotask(() =>
        listener?.({ data: { type: "fetch", id: message.id, ...answer(message) } }),
      );
    },
  };
  return { view, sent };
}

const text = (s: string) => toBase64(new TextEncoder().encode(s));

describe("fetch through the shell", () => {
  it("sends the request whole: method, address, headers and body", async () => {
    const { view, sent } = shell(() => ({ status: 201, headers: [], body: text("{}") }));
    await bridgeFetch(view)(
      new Request("http://media.lan:8477/api/v2/auth/sign-in", {
        method: "POST",
        headers: { Authorization: "Bearer t", "Content-Type": "application/json" },
        body: '{"email":"a@b.c"}',
      }),
    );
    expect(sent).toHaveLength(1);
    expect(sent[0]).toMatchObject({
      type: "fetch",
      method: "POST",
      url: "http://media.lan:8477/api/v2/auth/sign-in",
    });
    expect(new Map(sent[0].headers).get("authorization")).toBe("Bearer t");
    expect(new TextDecoder().decode(fromBase64(sent[0].body!))).toBe('{"email":"a@b.c"}');
  });

  it("sends no body with a GET", async () => {
    const { view, sent } = shell(() => ({ status: 200, headers: [], body: "" }));
    await bridgeFetch(view)(new Request("http://s/api/v2/me"));
    expect(sent[0].body).toBeUndefined();
  });

  it("answers with the shell's status, headers and bytes", async () => {
    const { view } = shell(() => ({
      status: 404,
      headers: [["content-type", "application/json"]],
      body: text('{"error":"not found"}'),
    }));
    const res = await bridgeFetch(view)(new Request("http://s/api/v2/items/x"));
    expect(res.status).toBe(404);
    expect(res.headers.get("content-type")).toBe("application/json");
    expect(await res.json()).toEqual({ error: "not found" });
  });

  it("keeps each answer with its own request when they cross", async () => {
    const { view } = shell((m) => ({ status: 200, headers: [], body: text(m.url) }));
    const f = bridgeFetch(view);
    const [a, b] = await Promise.all([f(new Request("http://s/a")), f(new Request("http://s/b"))]);
    expect([await a.text(), await b.text()]).toEqual(["http://s/a", "http://s/b"]);
  });

  it("fails as fetch does, with a TypeError, when the shell could not reach the server", async () => {
    const { view } = shell(() => ({ error: "No route to host" }));
    await expect(bridgeFetch(view)(new Request("http://s/a"))).rejects.toThrow(TypeError);
  });

  it("answers no request with a reply the shell sends after the page reloads", async () => {
    // The page before the reload: its request is still with the shell.
    const before: FetchMessage[] = [];
    void bridgeFetch({
      addEventListener: () => {},
      postMessage: (m) => before.push(m as FetchMessage),
    })(new Request("http://s/old"));
    let deliver: (data: unknown) => void = () => {};
    const sent: FetchMessage[] = [];
    const view: WebView = {
      addEventListener: (_, l) => (deliver = (data) => l({ data })),
      postMessage: (m) => sent.push(m as FetchMessage),
    };
    const reply = bridgeFetch(view)(new Request("http://s/new"));
    await vi.waitFor(() => expect(before.length + sent.length).toBe(2));
    deliver({ type: "fetch", id: before[0].id, status: 200, headers: [], body: text("old") });
    deliver({ type: "fetch", id: sent[0].id, status: 200, headers: [], body: text("new") });
    expect(await (await reply).text()).toBe("new");
    // The shells read the id as a number.
    expect(Number.isSafeInteger(sent[0].id)).toBe(true);
  });

  it("carries binary bodies, such as images, unchanged", async () => {
    const bytes = new Uint8Array([0, 255, 137, 80, 78, 71]);
    const { view } = shell(() => ({ status: 200, headers: [], body: toBase64(bytes) }));
    const res = await bridgeFetch(view)(new Request("http://s/i.png"));
    expect(new Uint8Array(await res.arrayBuffer())).toEqual(bytes);
  });

  it("decodes bodies with the runtime's own Uint8Array.fromBase64 where it has one", () => {
    const runtime = Uint8Array as { fromBase64?: (text: string) => Uint8Array };
    const own = vi.fn(() => new Uint8Array([7]));
    runtime.fromBase64 = own;
    try {
      expect(fromBase64("Bw==")).toEqual(new Uint8Array([7]));
      expect(own).toHaveBeenCalledWith("Bw==");
    } finally {
      delete runtime.fromBase64;
    }
  });
});

describe("telling the shell whose images to read with the device's token", () => {
  const global = globalThis as { chrome?: { webview?: WebView } };
  let sent: unknown[];
  const told = () => sent.filter((m) => (m as { type?: string }).type === "server");
  const me = { profiles: [{ id: "p", name: "Avery" }], account: { name: "Avery" } };
  const found = (base: string) =>
    ({ base, encrypted: true, health: { version: "0.61.1", status: "ok" } }) as never;

  function app(kept = new Map<string, string>()) {
    const server = fakeServer({ "GET /me": me, "POST /auth/sign-out": null });
    return new AppModel({
      storage: { get: (k) => kept.get(k), set: (k, v) => (v ? kept.set(k, v) : kept.delete(k)) },
      reporter: new Reporter(),
      fetch: server.fetch,
      deviceModel: "Xbox",
      client: "xbox",
    });
  }

  beforeEach(() => {
    sent = [];
    global.chrome = { webview: { addEventListener: () => {}, postMessage: (m) => sent.push(m) } };
  });
  afterEach(() => delete global.chrome);

  it("names the server's origin and token at each sign-in, and none at sign-out", async () => {
    const model = app();
    await model.signedIn(found("http://media.lan:8477"), { token: "t1", me } as never);
    await model.signOut();
    await model.signedIn(found("https://media.example.com"), { token: "t2", me } as never);
    expect(told()).toEqual([
      { type: "server", origin: "http://media.lan:8477", token: "t1" },
      { type: "server" },
      { type: "server", origin: "https://media.example.com", token: "t2" },
    ]);
  });

  it("names them at launch, from the kept sign-in", async () => {
    const kept = new Map([
      ["server", "https://media.example.com:8443"],
      ["token", "t3"],
    ]);
    await app(kept).start();
    expect(told()).toEqual([
      { type: "server", origin: "https://media.example.com:8443", token: "t3" },
    ]);
  });
});

describe("closing the desktop window", () => {
  const global = globalThis as { chrome?: { webview?: WebView } };
  let sent: unknown[];
  let tell: (data: unknown) => void;

  beforeEach(() => {
    sent = [];
    global.chrome = {
      webview: {
        addEventListener: (_, l) => (tell = (data) => l({ data })),
        postMessage: (m) => sent.push(m),
      },
    };
    answerShellClosing();
  });
  afterEach(() => delete global.chrome);

  it("lets the shell close it once each kept close has settled, one that fails too", async () => {
    let finish!: () => void;
    const slow = closeWithWindow(() => new Promise<void>((r) => (finish = r)));
    const failing = closeWithWindow(() => Promise.reject(new Error("offline")));
    tell({ type: "closing" });
    await new Promise((r) => setTimeout(r));
    expect(sent).toEqual([]);
    finish();
    await vi.waitFor(() => expect(sent).toEqual([{ type: "exit" }]));
    slow();
    failing();
  });

  it("closes nothing let go of, letting the shell close it at once", async () => {
    const close = vi.fn(async () => {});
    closeWithWindow(close)();
    tell({ type: "fetch", id: 1, error: "x" });
    tell({ type: "closing" });
    await vi.waitFor(() => expect(sent).toEqual([{ type: "exit" }]));
    expect(close).not.toHaveBeenCalled();
  });
});

describe("keeping the TV awake", () => {
  const global = globalThis as { chrome?: { webview?: WebView } };
  afterEach(() => delete global.chrome);

  it("tells the shell when video starts and stops playing", () => {
    const sent: unknown[] = [];
    global.chrome = { webview: { addEventListener: () => {}, postMessage: (m) => sent.push(m) } };
    keepAwake(true);
    keepAwake(false);
    expect(sent).toEqual([
      { type: "awake", on: true },
      { type: "awake", on: false },
    ]);
  });

  it("does nothing outside the shell", () => {
    expect(() => keepAwake(true)).not.toThrow();
  });
});
