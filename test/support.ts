// A fake server for the models' tests: the real API client over a fetch that
// answers each "METHOD /path" from a table and records every request.
import { createApi, type Schemas } from "@rabbit-ears/core";
import type { ViewerCtx } from "@rabbit-ears/core/data";
import { Reporter } from "@rabbit-ears/core/report";
import { render } from "@testing-library/react";
import { createElement, type ReactElement } from "react";
import { vi } from "vitest";
import { AppModel } from "../src/shared/app/model";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { NavProvider, type Nav, type Params } from "../src/xbox/nav";

export const PROFILE = "0190a000-0000-7000-8000-00000000000a";

export interface Call {
  method: string;
  path: string;
  /** "METHOD /path": the key of the route that answers it. */
  key: string;
  query: URLSearchParams;
  /** query as a plain object. */
  params: Record<string, string>;
  body?: unknown;
}

/** An answer: a JSON body, null for 204, a Response as is, or a function of the request that may answer later. */
export type Answer = ((call: Call) => unknown) | object | null;

export function fakeServer(routes: Record<string, Answer>) {
  const calls: Call[] = [];
  const fetch = async (req: Request): Promise<Response> => {
    const url = new URL(req.url);
    const text = await req.text();
    const path = url.pathname.replace(/^\/api\/v2/, "");
    const call: Call = {
      method: req.method,
      path,
      key: `${req.method} ${path}`,
      query: url.searchParams,
      params: Object.fromEntries(url.searchParams),
      body: text ? JSON.parse(text) : undefined,
    };
    calls.push(call);
    const route = routes[call.key];
    if (route === undefined)
      return json({ message: `No route for ${call.method} ${call.path}` }, 404);
    // As fetch, an aborted request rejects, even while its answer is held.
    const value = await new Promise((resolve, reject) => {
      req.signal.addEventListener("abort", () => reject(req.signal.reason));
      Promise.resolve(typeof route === "function" ? route(call) : route).then(resolve, reject);
    });
    if (value instanceof Response) return value;
    if (value === null) return new Response(null, { status: 204 });
    return json(value);
  };
  const api = createApi({ baseUrl: "http://s/api/v2", fetch });
  const ctx: ViewerCtx = { api, profile: { id: PROFILE } };
  /** The requests made to path, by any method. */
  const to = (path: string) => calls.filter((c) => c.path === path);
  return { api, ctx, calls, to, fetch };
}

/** An app model browsing as PROFILE on the fake server routes make. */
export async function browsing(routes: Record<string, Answer>) {
  const profile = { id: PROFILE, name: "Avery", hasPin: false };
  const server = fakeServer({
    // A stream with nothing to tell holds every poll.
    "GET /events": () => new Promise(() => {}),
    ...routes,
    [`POST /profiles/${PROFILE}/unlock`]: null,
  });
  const kept = new Map<string, string>();
  const model = new AppModel({
    storage: { get: (k) => kept.get(k), set: (k, v) => (v ? kept.set(k, v) : kept.delete(k)) },
    reporter: new Reporter(),
    fetch: server.fetch,
    deviceModel: "Xbox",
    client: "xbox",
  });
  await model.signedIn(
    { base: "http://s", encrypted: true, health: { version: "0.63.0", status: "ok" } } as never,
    { token: "t", me: { activeProfileId: PROFILE, profiles: [profile] } } as never,
  );
  await model.choose(profile as never);
  server.calls.length = 0;
  return { model, ...server };
}

/** Renders a screen as the shell shows it, recording the screens it pushes. */
export function renderScreen(model: AppModel, ui: ReactElement) {
  startFocus();
  const pushes: { route: string; params: Params }[] = [];
  const nav: Nav = {
    push: (route, params = {}) => pushes.push({ route, params }),
    pop: () => pushes.push({ route: "pop", params: {} }),
    tab: () => {},
  };
  render(
    createElement(ModelProvider, {
      model,
      children: createElement(NavProvider, { nav, children: ui }),
    }),
  );
  return { pushes };
}

export const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });

export const notFound = () => json({ message: "Not found" }, 404);

type Item = Schemas["Item"];

let next = 0;

/** An item of kind with the fields every item has, overridden by o. */
export function item(kind: Item["kind"], o: Partial<Item> = {}): Item {
  next++;
  return {
    id: `0190a000-0000-7000-8000-${String(next).padStart(12, "0")}`,
    libraryId: "0190a000-0000-7000-8000-0000000000ff",
    kind,
    parsedTitle: `${kind} ${next}`,
    addedAt: "2026-01-01T00:00:00Z",
    createdAt: "2026-01-01T00:00:00Z",
    modifiedAt: "2026-01-01T00:00:00Z",
    ...o,
  };
}

export function state(itemId: string, o: Partial<Schemas["WatchState"]> = {}) {
  return {
    itemId,
    positionMs: 0,
    watched: false,
    playCount: 0,
    changedAt: "2026-01-01T00:00:00Z",
    ...o,
  } satisfies Schemas["WatchState"];
}

/** A page of a listing, the last. */
export const page = <T>(items: T[]) => ({ items });

/**
 * Lays out a .grid of six columns and 200 px tiles at 240 px a row, as jsdom
 * does no layout, scrolled by top() px; the window is 768 px tall. Returns the undo.
 */
export function stubGrid(top: () => number) {
  const style = window.getComputedStyle;
  const rect = HTMLElement.prototype.getBoundingClientRect;
  const stubs = [
    vi.spyOn(window, "getComputedStyle").mockImplementation((e, p) =>
      e.classList.contains("grid")
        ? ({
            gridTemplateColumns: "254px 254px 254px 254px 254px 254px",
            rowGap: "40px",
          } as CSSStyleDeclaration)
        : style(e, p),
    ),
    vi.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockImplementation(function (
      this: HTMLElement,
    ) {
      return this.classList.contains("tile") ? 200 : 0;
    }),
    vi.spyOn(HTMLElement.prototype, "getBoundingClientRect").mockImplementation(function (
      this: HTMLElement,
    ) {
      return this.classList.contains("grid") ? ({ top: -top() } as DOMRect) : rect.call(this);
    }),
  ];
  return () => stubs.forEach((s) => s.mockRestore());
}
