import { afterEach, describe, expect, it, vi } from "vitest";
import {
  bridgeFetch,
  fromBase64,
  keepAwake,
  toBase64,
  type FetchMessage,
  type FetchReply,
  type WebView,
} from "../src/shared/platform/host";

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
