// A show's page on both apps, read from the show's progress, drawn as it is
// from every episode and state, which a server without one show's progress
// (before 0.59.0) still answers with.
import type { Schemas } from "@rabbit-ears/core";
import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { describe, expect, it, onTestFinished, vi } from "vitest";
import { NavContext, type Nav } from "../src/desktop/nav";
import { DetailPage } from "../src/desktop/screens/detail";
import { ModelProvider } from "../src/shared/ui/model-context";
import { AGGREGATE_MS } from "../src/shared/ui/shown";
import { DetailScreen } from "../src/xbox/screens/detail";
import {
  PROFILE,
  browsing,
  item,
  notFound,
  page,
  renderScreen,
  state,
  type Answer,
} from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;
const PROGRESS = `/profiles/${PROFILE}/show-progress`;
const meta = (o: Partial<NonNullable<Schemas["Item"]["metadata"]>>) => ({
  provider: "tmdb" as const,
  status: "matched" as const,
  ...o,
});

/**
 * A show without a runtime of its own: Season 1 dated, Season 2 dated only by
 * its first episode, Specials not at all; one episode watched and the next in
 * progress, or every one watched.
 */
function caminandes(watched: "some" | "all") {
  const show = item("show", { metadata: meta({ title: "Caminandes" }) });
  const s1 = item("season", {
    parentId: show.id,
    seasonNumber: 1,
    metadata: meta({ releaseDate: "2013-09-01" }),
  });
  const s2 = item("season", { parentId: show.id, seasonNumber: 2 });
  const sp = item("season", { parentId: show.id, seasonNumber: 0, parsedTitle: "Specials" });
  const ep = (s: Schemas["Item"], n: number, releaseDate?: string) =>
    item("episode", {
      parentId: s.id,
      showId: show.id,
      seasonNumber: s.seasonNumber,
      episodeNumber: n,
      metadata: meta({ title: `Part ${n}`, runtimeMinutes: 25, releaseDate }),
    });
  const [e11, e12, e21, e22, x1] = [
    ep(s1, 1),
    ep(s1, 2),
    ep(s2, 1, "2016-02-01"),
    ep(s2, 2),
    ep(sp, 1),
  ];
  const episodes = [e11, e12, e21, e22, x1];
  const at = (day: number) => `2026-01-0${day}T00:00:00Z`;
  const states =
    watched === "all"
      ? episodes.map((e, i) => state(e.id, { watched: true, lastPlayedAt: at(i + 1) }))
      : [
          state(e11.id, { watched: true, lastPlayedAt: at(1) }),
          state(e12.id, { positionMs: 10 * 60000, lastPlayedAt: at(2) }),
        ];
  const season = (s: Schemas["Item"], n: number, unwatched: number, step: number) => ({
    seasonId: s.id,
    episodes: n,
    unwatched,
    inProgress: watched === "some" && s === s1,
    watchStep: step,
  });
  // As the server counts them, its next episode by the same rule as playTarget.
  const progress =
    watched === "all"
      ? {
          showId: show.id,
          seasons: 3,
          episodes: 5,
          unwatched: 0,
          inProgress: false,
          watchStep: 100,
          seasonProgress: [season(s1, 2, 0, 100), season(s2, 2, 0, 100), season(sp, 1, 0, 100)],
        }
      : {
          showId: show.id,
          seasons: 3,
          episodes: 5,
          unwatched: 4,
          inProgress: true,
          nextEpisodeId: e12.id,
          watchStep: 20,
          seasonProgress: [season(s1, 2, 1, 50), season(s2, 2, 2, 0), season(sp, 1, 1, 0)],
        };
  const routes = (withProgress: boolean): Record<string, Answer> => ({
    [`GET /items/${show.id}`]: show,
    "GET /items": (c) =>
      c.query.get("kind") === "season"
        ? page([s2, sp, s1])
        : page(episodes.filter((e) => e.parentId === c.query.get("parentId")).reverse()),
    [`GET ${STATES}`]: page(states),
    [`PUT ${STATES}/batch`]: null,
    ...Object.fromEntries(
      episodes.flatMap((e) => [
        [`GET /items/${e.id}`, e],
        [`GET ${STATES}/${e.id}`, states.find((w) => w.itemId === e.id) ?? notFound],
      ]),
    ),
    ...(withProgress && { [`GET ${PROGRESS}/${show.id}`]: progress }),
  });
  return { show, e11, e12, routes };
}

/** Draws the show's page on app, from its progress or not: its markup, and the server's record. */
async function draw(app: "xbox" | "desktop", show: string, routes: Record<string, Answer>) {
  const s = await browsing(routes);
  let played: unknown[] = [];
  if (app === "xbox") played = renderScreen(s.model, <DetailScreen params={{ id: show }} />).pushes;
  else {
    const nav: Nav = {
      push: (route, params) => played.push({ route, params }),
      back: () => {},
      section: () => {},
    };
    render(
      <ModelProvider model={s.model}>
        <NavContext.Provider value={nav}>
          <DetailPage params={{ id: show }} />
        </NavContext.Provider>
      </ModelProvider>,
    );
  }
  await screen.findByText("Specials");
  // The Xbox focuses its Play once drawn; the focus class comes in a later render.
  if (app === "xbox")
    await waitFor(() => expect(document.querySelector(".focused")).not.toBeNull());
  return { ...s, html: document.body.innerHTML, played };
}

describe.each(["xbox", "desktop"] as const)("a show's page on %s", (app) => {
  it("resumes the episode in progress, its seasons drawn as from every episode", async () => {
    const { show, e12, routes } = caminandes("some");
    const full = (await draw(app, show.id, routes(false))).html;
    cleanup();
    const s = await draw(app, show.id, routes(true));
    expect(s.html).toBe(full);
    expect(screen.getByText("S1 E2 · Part 2")).toBeTruthy();
    expect(
      screen.getByText(app === "xbox" ? "15m left in S1 E2" : "15m left", { exact: false }),
    ).toBeTruthy();
    // The show has no runtime, so it states none; a season with none takes its first episode's.
    expect(screen.getByText(/^2 seasons/)).toBeTruthy();
    // Season 2's year is its first episode's.
    expect(screen.getByText("25m · 2 episodes · 2013")).toBeTruthy();
    expect(screen.getByText("25m · 2 episodes · 2016")).toBeTruthy();
    expect(screen.getByText("25m · 1 episode")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Resume" }));
    expect(s.played).toEqual([{ route: "player", params: { id: e12.id } }]);
    expect(screen.getByRole("button", { name: "Mark as watched" })).toBeTruthy();
    expect(s.to(STATES)).toEqual([]);
    expect(s.to(`/items/${e12.id}`)).toHaveLength(1);
    expect(s.to(`${STATES}/${e12.id}`)).toHaveLength(1);
  });

  it("resumes the episode in progress in the edition its position was saved in", async () => {
    const { show, e12, routes } = caminandes("some");
    const saved = state(e12.id, { positionMs: 10 * 60000, editionId: "extended" });
    for (const withProgress of [true, false]) {
      const r = routes(withProgress);
      const states = (r[`GET ${STATES}`] as { items: Schemas["WatchState"][] }).items;
      const s = await draw(app, show.id, {
        ...r,
        [`GET ${STATES}/${e12.id}`]: saved,
        [`GET ${STATES}`]: page(states.map((w) => (w.itemId === e12.id ? saved : w))),
      });
      fireEvent.click(screen.getByRole("button", { name: "Resume" }));
      expect(s.played).toEqual([{ route: "player", params: { id: e12.id, edition: "extended" } }]);
      cleanup();
    }
  });

  it("reads itself again for an episode named without its show at most once a minute", async () => {
    const { show, routes } = caminandes("some");
    const s = await draw(app, show.id, routes(true));
    const reads = () => s.to(`/items/${show.id}`).length;
    act(() => s.model.announce({ id: "another-episode" }));
    await new Promise((r) => setTimeout(r, 50));
    expect(reads()).toBe(1);
    act(() => s.model.announce({ id: show.id }));
    await waitFor(() => expect(reads()).toBe(2));
    onTestFinished(() => void vi.useRealTimers());
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(Date.now() + AGGREGATE_MS);
    act(() => s.model.announce({ id: "yet-another-episode" }));
    await waitFor(() => expect(reads()).toBe(3));
  });

  it("plays the first episode from the start with every one watched", async () => {
    const { show, e11, routes } = caminandes("all");
    const full = (await draw(app, show.id, routes(false))).html;
    cleanup();
    const s = await draw(app, show.id, routes(true));
    expect(s.html).toBe(full);
    fireEvent.click(screen.getByRole("button", { name: "Play" }));
    expect(s.played).toEqual([{ route: "player", params: { id: e11.id, positionMs: "0" } }]);
    expect(screen.getByText("S1 E1 · Part 1")).toBeTruthy();
    expect(screen.getByRole("button", { name: "Mark as unwatched" })).toBeTruthy();
    expect(s.calls.filter((c) => c.path.startsWith(STATES))).toEqual([]);
  });
});
