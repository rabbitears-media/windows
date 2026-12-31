// The server's recorded answers, read through the app's own code: the oldest
// server it has a recording of, the one it is built for, and that one with
// fields, values and features no client has seen.
import { ApiError } from "@rabbit-ears/core";
import { Reporter } from "@rabbit-ears/core/report";
import { act, render, screen, waitFor } from "@testing-library/react";
import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { App as DesktopApp } from "../src/desktop/app";
import { loadDetail } from "../src/shared/app/detail";
import { entryTitle, loadHome } from "../src/shared/app/home";
import { loadTitles } from "../src/shared/app/library";
import { AppModel } from "../src/shared/app/model";
import { search } from "../src/shared/app/search";
import { findServer } from "../src/shared/app/server";
import { Playback } from "../src/shared/player/playback";
import { ModelProvider } from "../src/shared/ui/model-context";
import { App as XboxApp } from "../src/xbox/app";
import { json, renderScreen } from "./support";

const SETS = ["0.60.0", "current", "future"];
const BASE = "https://media.example.com";
const UUID = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/g;

interface Recorded {
  file: string;
  method: string;
  path: string;
  status: number;
}

function recorded(set: string) {
  const read = (file: string) => JSON.parse(readFileSync(`test/contract/${set}/${file}`, "utf8"));
  const files: Recorded[] = read("manifest.json").files.filter((f: Recorded) =>
    f.file.endsWith(".json"),
  );
  const path = (file: string) => new URL(files.find((f) => f.file === file)!.path, BASE);
  return { files, answer: read, path };
}

/**
 * A server answering each request with the set's recorded answer for that
 * method and path: the same path first, else one with other ids; a success
 * before a refusal; then the one whose query matches most. A read it holds no
 * answer for is an empty page, a write an empty success. No set records the
 * event stream: its poll is held, as one with nothing to tell.
 */
function transport(set: string) {
  const { files, answer } = recorded(set);
  return async (req: Request): Promise<Response> => {
    const url = new URL(req.url);
    if (url.pathname.endsWith("/events")) return new Promise(() => {});
    const ids = (p: string) => p.replace(UUID, "{id}");
    const score = (f: Recorded) => {
      const at = new URL(f.path, BASE);
      if (f.method !== req.method || ids(at.pathname) !== ids(url.pathname)) return -1;
      const same = [...at.searchParams].filter(([k, v]) => url.searchParams.get(k) === v).length;
      return (at.pathname === url.pathname ? 100 : 0) + (f.status < 300 ? 10 : 0) + same;
    };
    const best = files
      .map((f) => ({ f, s: score(f) }))
      .filter((x) => x.s >= 0)
      .sort((a, b) => b.s - a.s)[0];
    if (best) return json(answer(best.f.file), best.f.status);
    return req.method === "GET" ? json({ items: [] }) : new Response(null, { status: 204 });
  };
}

/** The ids of the elements of a kind no client knows yet, which the app leaves out. */
function unknownKinds(value: unknown, ids = new Set<string>()): Set<string> {
  if (typeof value !== "object" || value === null) return ids;
  const v = value as Record<string, unknown>;
  if (v.kind === "future-value" && typeof v.id === "string") ids.add(v.id);
  for (const child of Object.values(v)) unknownKinds(child, ids);
  return ids;
}

/** A reporter that fails the read: no recorded answer may leave a mark unread. */
const raise = (_: string, e: unknown) => {
  throw e;
};

/** A model whose device is signed in to the set's server, as a launch finds it. */
function kept(set: string, fetch = transport(set)) {
  const store = new Map([
    ["server", BASE],
    ["token", "t"],
  ]);
  const model = new AppModel({
    storage: { get: (k) => store.get(k), set: (k, v) => (v ? store.set(k, v) : store.delete(k)) },
    reporter: new Reporter(),
    fetch,
    deviceModel: "Xbox",
    client: "xbox",
  });
  return { model, store };
}

/** A model browsing the set's server as the profile its Home was recorded for. */
async function browsing(set: string) {
  const { model } = kept(set);
  await model.start();
  const id = recorded(set).path("getHome.json").pathname.split("/")[4];
  await model.choose(model.profiles.find((p) => p.id === id)!);
  return model;
}

describe.each(SETS)("the %s server's answers", (set) => {
  const { answer, path } = recorded(set);
  const idOf = (file: string) => path(file).pathname.split("/").pop()!;
  const unknown = unknownKinds(recorded(set).files.map((f) => answer(f.file)));
  const known = (ids: string[]) => expect(ids.filter((id) => unknown.has(id))).toEqual([]);

  it("find the server by its Health", async () => {
    const found = await findServer("media.example.com", transport(set));
    expect(found.health.version).toBe(answer("getHealth.json").version);
  });

  it("launch to Who's watching from Me, keeping the sign-in", async () => {
    const { model, store } = kept(set);
    await model.start();
    expect(model.phase).toEqual({ kind: "who" });
    expect(model.profiles.length).toBeGreaterThan(0);
    for (const p of model.profiles) expect(typeof p.name).toBe("string");
    expect(store.get("token")).toBe("t");
  });

  it("read Me's 401 as the server no longer taking the sign-in", async () => {
    const { model, store } = kept(set, async () => json(answer("getMe-401.json"), 401));
    await model.start();
    expect(model.phase).toEqual({ kind: "server" });
    expect(store.has("token")).toBe(false);
  });

  it("read Home's rows, every entry titled", async () => {
    const rows = await loadHome((await browsing(set)).viewer);
    expect(rows.length).toBeGreaterThan(0);
    for (const r of rows) for (const e of r.entries) expect(typeof entryTitle(e)).toBe("string");
    known(rows.flatMap((r) => r.entries.map((e) => e.item!.id)));
  });

  it("read the Movies tab, and the TV tab without the movies listed for it", async () => {
    const model = await browsing(set);
    const movies = await loadTitles(model.viewer, "movie", raise);
    expect(movies.length).toBeGreaterThan(0);
    for (const t of movies) expect(typeof t.title).toBe("string");
    known(movies.map((t) => t.id));
    // The recording holds one listing, of a library of movies, which it answers for either tab.
    expect(await loadTitles(model.viewer, "show", raise)).toEqual([]);
  });

  it("read a movie's page, a show's with its seasons, progress and episodes, and one not found", async () => {
    const ctx = (await browsing(set)).viewer;
    expect((await loadDetail(ctx, idOf("getItem-movie.json"), raise)).item.kind).toBe("movie");
    const show = await loadDetail(ctx, idOf("getItem-show.json"), raise);
    expect(show.item.kind).toBe("show");
    expect(show.seasons.length).toBeGreaterThan(0);
    expect(show.progress?.seasonProgress?.map((p) => p.seasonId)).toEqual(
      show.seasons.map((s) => s.id),
    );
    expect(show.target).toBeDefined();
    expect(show.episodes.length).toBeGreaterThan(0);
    known([...show.seasons, ...show.episodes].map((i) => i.id));
    const missing = await loadDetail(ctx, idOf("getItem-404.json"), raise).catch((e: unknown) => e);
    expect(missing).toBeInstanceOf(ApiError);
    expect((missing as ApiError).status).toBe(404);
  });

  it("read Search's matches", async () => {
    const q = path("search.json").searchParams.get("q")!;
    const hits = await search((await browsing(set)).viewer, q, raise);
    expect(Object.values(hits).flat().length).toBeGreaterThan(0);
    known(Object.values(hits).flatMap((h) => h.map((x) => x.id)));
  });

  it("start playback", async () => {
    const model = await browsing(set);
    const playback = new Playback(model.api, {
      profileId: model.profile!.id,
      itemId: idOf("getItem-movie.json"),
      snapshot: async () => ({}) as never,
    });
    expect(typeof (await playback.start()).streamUrl).toBe("string");
  });

  it.each([
    ["Xbox", (m: AppModel) => renderScreen(m, <XboxApp />)],
    [
      "desktop",
      (m: AppModel) =>
        render(
          <ModelProvider model={m}>
            <DesktopApp />
          </ModelProvider>,
        ),
    ],
  ])("launch the %s app signed in to Home", async (_n, show) => {
    const { model, store } = kept(set);
    show(model);
    await waitFor(() => expect(model.phase.kind).toBe("who"));
    const id = path("getHome.json").pathname.split("/")[4];
    await act(() => model.choose(model.profiles.find((p) => p.id === id)!));
    await waitFor(() => expect(document.documentElement.dataset.ready).toBe("home"));
    expect(screen.queryByText("Home isn’t available right now.")).toBeNull();
    expect(model.phase.kind).toBe("browsing");
    expect(store.get("token")).toBe("t");
  });
});
