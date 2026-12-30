// An episode shows its own still, which the server keeps as its poster; its
// backdrop is the show's, inherited. Art is asked of the server by address, so
// the requests say which image a page drew. Home's tiles name an episode by its
// own title.
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import type { ReactElement } from "react";
import { afterEach, describe, expect, it } from "vitest";
import { NavContext, type Nav } from "../src/desktop/nav";
import { DetailPage } from "../src/desktop/screens/detail";
import { HomePage } from "../src/desktop/screens/home";
import { ModelProvider } from "../src/shared/ui/model-context";
import { DetailScreen, SeasonScreen } from "../src/xbox/screens/detail";
import { HomeScreen } from "../src/xbox/screens/home";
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

let n = 0;
/** An episode with a still of its own and the show's backdrop it inherits, at addresses no other test shares. */
function episode(o: Partial<Parameters<typeof item>[1]> = {}) {
  n++;
  return item("episode", {
    episodeNumber: 1,
    posterUrl: `/art/still-${n}.jpg`,
    backdropUrl: `/art/show-backdrop-${n}.jpg`,
    ...o,
  });
}

const drawn = (calls: { path: string }[]) =>
  calls.filter((c) => c.path.startsWith("/art/")).map((c) => c.path);

function desktop(model: Parameters<typeof ModelProvider>[0]["model"], ui: ReactElement) {
  const nav: Nav = { push: () => {}, back: () => {}, section: () => {} };
  render(
    <ModelProvider model={model}>
      <NavContext.Provider value={nav}>{ui}</NavContext.Provider>
    </ModelProvider>,
  );
}

afterEach(cleanup);

describe.each(["xbox", "desktop"] as const)("an episode's art on %s", (app) => {
  const draw = (model: Parameters<typeof desktop>[0], id: string, season = false) =>
    app === "xbox"
      ? renderScreen(
          model,
          season ? <SeasonScreen params={{ id }} /> : <DetailScreen params={{ id }} />,
        )
      : desktop(model, <DetailPage params={{ id }} />);

  it("is its still on its own page and on its neighbors' tiles", async () => {
    const e = episode();
    const next = episode({ episodeNumber: 2 });
    const routes: Record<string, Answer> = {
      [`GET /items/${e.id}`]: e,
      [`GET ${STATES}/${e.id}`]: () => notFound(),
      [`GET /items/${e.id}/related`]: { collections: [], next },
      "GET /media-files": page([]),
    };
    const s = await browsing(routes);
    draw(s.model, e.id);
    await screen.findByText("Next episode");
    await waitFor(() => expect(drawn(s.calls)).toHaveLength(2));
    expect(drawn(s.calls).sort()).toEqual([e.posterUrl, next.posterUrl].sort());
  });

  it("is its still in a season's episode rows", async () => {
    const season = item("season", { seasonNumber: 1 });
    const e1 = episode({ parentId: season.id, seasonNumber: 1 });
    const e2 = episode({ parentId: season.id, seasonNumber: 1, episodeNumber: 2 });
    const s = await browsing({
      [`GET /items/${season.id}`]: season,
      "GET /items": page([e1, e2]),
      [`GET ${STATES}`]: page([]),
    });
    draw(s.model, season.id, true);
    await screen.findByRole("button", { name: /^1\. /, hidden: true });
    await waitFor(() => expect(drawn(s.calls).length).toBeGreaterThanOrEqual(2));
    const art = drawn(s.calls);
    expect(art).toContain(e1.posterUrl);
    expect(art).toContain(e2.posterUrl);
    expect(art.filter((p) => p.includes("show-backdrop"))).toEqual([]);
  });
});

describe.each(["xbox", "desktop"] as const)("an episode's art on %s Home", (app) => {
  it("is the show's backdrop on the hero", async () => {
    const show = item("show", {
      backdropUrl: "/art/home-show-backdrop.jpg",
      posterUrl: "/art/home-show-poster.jpg",
    });
    const e = episode({ showId: show.id, showTitle: "The Show" });
    const s = await browsing({
      [`GET /profiles/${PROFILE}/home`]: {
        rows: [
          {
            kind: "continue_watching",
            entries: [{ item: e, show, watchState: state(e.id, { positionMs: 60_000 }) }],
          },
        ],
      },
    });
    if (app === "xbox") renderScreen(s.model, <HomeScreen params={{}} />);
    else desktop(s.model, <HomePage params={{}} />);
    await screen.findByText("Continue watching");
    await waitFor(() => expect(drawn(s.calls)).toHaveLength(1));
    expect(drawn(s.calls)).toEqual(["/art/home-show-backdrop.jpg"]);
  });
});

describe.each(["xbox", "desktop"] as const)("a Next up tile on %s Home", (app) => {
  it("names the episode, with its show in the line", async () => {
    const e = episode({
      showTitle: "The Show",
      seasonNumber: 1,
      episodeNumber: 5,
      metadata: { provider: "tmdb", status: "matched", title: "The Pilot", runtimeMinutes: 28 },
    });
    const s = await browsing({
      [`GET /profiles/${PROFILE}/home`]: { rows: [{ kind: "next_up", entries: [{ item: e }] }] },
    });
    if (app === "xbox") renderScreen(s.model, <HomeScreen params={{}} />);
    else desktop(s.model, <HomePage params={{}} />);
    expect(await screen.findByText("The Pilot")).toBeTruthy();
    expect(screen.getByText("28m · The Show")).toBeTruthy();
    expect(screen.queryByText("The Show")).toBeNull();
  });
});
