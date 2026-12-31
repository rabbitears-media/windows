// What the page asks of the device it runs on. In the shell's WebView2
// (shells/) the shell carries the page's API requests to the server, whose API
// answers no other origin, and adds the device's token to the page's requests
// for the server's images. In a browser, as in development and the screenshot
// run, the page fetches both itself.

type Fetch = (req: Request) => Promise<Response>;

/** The shell's WebView2 messaging, absent in a plain browser. */
export interface WebView {
  postMessage(message: unknown): void;
  addEventListener(type: "message", listener: (e: { data: unknown }) => void): void;
}

/** A request the page hands the shell; the body is base64. */
export interface FetchMessage {
  type: "fetch";
  id: number;
  method: string;
  url: string;
  headers: [string, string][];
  body?: string;
}

/** The shell's answer to a FetchMessage: the response, or why none came. */
export type FetchReply =
  | { type: "fetch"; id: number; status: number; headers: [string, string][]; body: string }
  | { type: "fetch"; id: number; error: string };

export const webView = (): WebView | undefined =>
  (globalThis as { chrome?: { webview?: WebView } }).chrome?.webview;

export function toBase64(bytes: Uint8Array): string {
  let s = "";
  for (let i = 0; i < bytes.length; i += 0x8000)
    s += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(s);
}

export function fromBase64(text: string): Uint8Array<ArrayBuffer> {
  // A WebView2 Runtime before Chromium 140 lacks it.
  const own = (Uint8Array as { fromBase64?: (text: string) => Uint8Array<ArrayBuffer> }).fromBase64;
  if (own) return own(text);
  const s = atob(text);
  const bytes = new Uint8Array(s.length);
  for (let i = 0; i < s.length; i++) bytes[i] = s.charCodeAt(i);
  return bytes;
}

/** fetch through the shell: each request is sent whole and answered whole, so it suits API calls and images, not streams. */
export function bridgeFetch(view: WebView): Fetch {
  // Ids start at a random point each load, so a reply the shell sends to the page it had before a
  // reload resolves no request of this one. They stay integers below 2^31, which the shells read
  // as numbers.
  let next = 1 + Math.floor(Math.random() * 2 ** 30);
  const waiting = new Map<number, (reply: FetchReply) => void>();
  view.addEventListener("message", (e) => {
    const reply = e.data as FetchReply;
    if (reply?.type !== "fetch") return;
    waiting.get(reply.id)?.(reply);
    waiting.delete(reply.id);
  });
  return async (req) => {
    const id = next++;
    const body = ["GET", "HEAD"].includes(req.method)
      ? undefined
      : toBase64(new Uint8Array(await req.arrayBuffer()));
    const message: FetchMessage = {
      type: "fetch",
      id,
      method: req.method,
      url: req.url,
      headers: [...req.headers],
      ...(body ? { body } : {}),
    };
    const reply = await new Promise<FetchReply>((resolve) => {
      waiting.set(id, resolve);
      view.postMessage(message);
    });
    // A failure reads as fetch's own: a TypeError, as when the network is down.
    if ("error" in reply) throw new TypeError(reply.error);
    const nobody = reply.status === 204 || reply.status === 304 || req.method === "HEAD";
    return new Response(nobody ? null : fromBase64(reply.body), {
      status: reply.status,
      headers: reply.headers,
    });
  };
}

/** How this page reaches the network. */
export function hostFetch(): Fetch {
  const view = webView();
  return view ? bridgeFetch(view) : (req) => globalThis.fetch(req);
}

/**
 * The server whose images the shell lets the page's <img> read, by adding the
 * device's token to image requests on exactly that origin and to nothing else;
 * neither field after sign-out.
 */
export type ServerMessage = { type: "server"; origin: string; token: string } | { type: "server" };

/** Tells the shell the signed-in server and the device's token, or with neither that there is none. */
export function shareSignIn(base?: string, token?: string) {
  const message: ServerMessage =
    base && token ? { type: "server", origin: new URL(base).origin, token } : { type: "server" };
  webView()?.postMessage(message);
}

/** Leaves the app; a browser has nowhere to go. */
export function exitApp() {
  webView()?.postMessage({ type: "exit" });
}

// What the desktop window waits for as it closes, as an open player ending its session.
const closings = new Set<() => Promise<void>>();

/** Has the desktop window's close wait for close until the returned function lets go of it. */
export function closeWithWindow(close: () => Promise<void>): () => void {
  closings.add(close);
  return () => void closings.delete(close);
}

/**
 * Answers the desktop shell's closing, which it sends as the person first closes the window and
 * holds the close for: once every closeWithWindow has settled, exit lets the shell close it. The
 * app's exit would cut off a request still on its way through the shell.
 */
export function answerShellClosing() {
  webView()?.addEventListener("message", (e) => {
    if ((e.data as { type?: string })?.type !== "closing") return;
    void Promise.allSettled([...closings].map((close) => close())).then(() => exitApp());
  });
}

/** Tells the Xbox shell whether Back is the system's to take, which suspends the app, or the page's. */
export function shareRoot(on: boolean) {
  webView()?.postMessage({ type: "root", on });
}

/** While on, the shell keeps the screen from dimming, which it cannot tell video playing from idle. */
export function keepAwake(on: boolean) {
  webView()?.postMessage({ type: "awake", on });
}

/** Calls back on each Back the shell passes on, as the system's Back request comes to it. */
export function onShellBack(back: () => void) {
  webView()?.addEventListener("message", (e) => {
    if ((e.data as { type?: string })?.type === "back") back();
  });
}

/** The model the server records for this device. */
export const DEVICE_MODEL = "Xbox";

/**
 * The machine's own name, as its settings name it, which the shell sets as the global
 * `rabbitEarsDeviceName` before the page loads; none in a browser, or a blank one.
 */
export function shellDeviceName(): string | undefined {
  const name = (globalThis as { rabbitEarsDeviceName?: unknown }).rabbitEarsDeviceName;
  return typeof name === "string" ? name.trim() || undefined : undefined;
}
