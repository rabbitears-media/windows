import { renderHook, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { describe, expect, it, vi } from "vitest";
import { ModelProvider } from "../src/shared/ui/model-context";
import { opener, usePlayOn } from "../src/shared/ui/play";
import { PROFILE, browsing, item, json, state } from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;

async function hook(routes: Parameters<typeof browsing>[0], alone?: boolean) {
  const { model } = await browsing(routes);
  const pushes: { route: string; params?: Record<string, string> }[] = [];
  const nav = {
    push: (route: string, params?: Record<string, string>) => pushes.push({ route, params }),
  };
  const wrapper = ({ children }: { children: ReactNode }) => (
    <ModelProvider model={model}>{children}</ModelProvider>
  );
  const { result } = renderHook(() => usePlayOn(nav, "play.test", alone), { wrapper });
  return { model, nav, pushes, play: result.current };
}

describe("usePlayOn", () => {
  it("plays a request, alone when asked", async () => {
    const { pushes, play } = await hook({}, true);
    play.request({ id: "m", positionMs: 0 });
    expect(pushes).toEqual([{ route: "player", params: { id: "m", positionMs: "0", alone: "1" } }]);
  });

  it("plays what a title's Play plays: a movie in progress resumes", async () => {
    const movie = item("movie");
    const { pushes, play } = await hook({
      [`GET ${STATES}/${movie.id}`]: state(movie.id, { positionMs: 60000 }),
    });
    play.title(movie)();
    await waitFor(() => expect(pushes).toEqual([{ route: "player", params: { id: movie.id } }]));
  });

  it("plays a title once when asked again while its read is pending, and again after", async () => {
    const movie = item("movie");
    const { pushes, play } = await hook({
      [`GET ${STATES}/${movie.id}`]: state(movie.id, { positionMs: 60000 }),
    });
    play.title(movie)();
    play.title(movie)();
    await waitFor(() => expect(pushes).toHaveLength(1));
    await new Promise((r) => setTimeout(r, 50));
    expect(pushes).toHaveLength(1);
    play.title(movie)();
    await waitFor(() => expect(pushes).toHaveLength(2));
  });

  it("reports a title it cannot read under its context and tells the viewer", async () => {
    const movie = item("movie");
    const { model, pushes, play } = await hook({
      [`GET ${STATES}/${movie.id}`]: () => json({ message: "down" }, 500),
    });
    const fail = vi.spyOn(model, "fail");
    play.title(movie)();
    await waitFor(() =>
      expect(fail).toHaveBeenCalledWith("play.test", expect.anything(), "Couldn’t play it."),
    );
    expect(pushes).toEqual([]);
  });
});

describe("opener", () => {
  it("opens any title's details, a season's too", () => {
    const pushes: unknown[] = [];
    const open = opener({ push: (route, params) => pushes.push({ route, params }) });
    for (const title of [item("season", { id: "s" }), item("movie", { id: "m" })]) open(title);
    expect(pushes).toEqual([
      { route: "detail", params: { id: "s" } },
      { route: "detail", params: { id: "m" } },
    ]);
  });
});
