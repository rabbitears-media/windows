// Home, a library and a title's details apply the newest read, however late an
// older one answers.
import { Reporter } from "@rabbit-ears/core/report";
import { act, fireEvent, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { AppModel } from "../src/shared/app/model";
import { DetailScreen } from "../src/xbox/screens/detail";
import { HomeScreen } from "../src/xbox/screens/home";
import { LibraryScreen } from "../src/xbox/screens/library";
import {
  PROFILE,
  fakeServer,
  item,
  notFound,
  page,
  renderScreen,
  state,
  type Answer,
} from "./support";

/** A model browsing as PROFILE whose answers are computed when asked, and delivered once the gate then in force opens. */
async function gated(routes: Record<string, Answer>) {
  const profile = { id: PROFILE, name: "Avery", hasPin: false };
  const server = fakeServer({ ...routes, [`POST /profiles/${PROFILE}/unlock`]: null });
  let gate = Promise.resolve();
  let held = /^$/;
  const model = new AppModel({
    storage: { get: () => undefined, set: () => {} },
    reporter: new Reporter(),
    fetch: async (req) => {
      const mine = held.test(new URL(req.url).pathname) ? gate : undefined;
      const answer = await server.fetch(req);
      await mine;
      return answer;
    },
    deviceModel: "Xbox",
    client: "xbox",
  });
  await model.signedIn(
    { base: "http://s", encrypted: true, health: { version: "0.61.1", status: "ok" } } as never,
    { token: "t", me: { activeProfileId: PROFILE, profiles: [profile] } } as never,
  );
  await model.choose(profile as never);
  return {
    model,
    /** Holds back the answers to the requests for path made from now on; the result lets them through. */
    hold: (path: RegExp) => {
      held = path;
      let open!: () => void;
      gate = new Promise<void>((r) => (open = r));
      return () => act(async () => open());
    },
    /** Lets the requests a screen has just made be answered, as of now. */
    asked: () => act(() => new Promise((r) => setTimeout(r, 20))),
  };
}

describe("a screen with two reads in flight", () => {
  it("shows the second Home read though the first answers after it", async () => {
    const meta = { provider: "tmdb" as const, status: "matched" as const };
    const [alpha, bravo] = ["Alpha", "Bravo"].map((t) =>
      item("movie", { parsedTitle: t, metadata: meta }),
    );
    let rows: unknown[] = [];
    const { model, hold, asked } = await gated({
      [`GET /profiles/${PROFILE}/home`]: () => ({ rows }),
    });
    renderScreen(model, <HomeScreen params={{}} />);
    await screen.findByText("Nothing here yet.");
    const strip = (i: typeof alpha) => [{ kind: "recently_added", entries: [{ item: i }] }];

    rows = strip(alpha);
    const first = hold(/\/home$/);
    act(() => model.announce({ id: alpha.id }));
    await asked();
    rows = strip(bravo);
    const second = hold(/\/home$/);
    act(() => model.announce({ id: bravo.id }));
    await asked();

    await second();
    await screen.findByLabelText(/^Bravo/);
    await first();
    expect(screen.getByLabelText(/^Bravo/)).toBeTruthy();
    expect(screen.queryByLabelText(/^Alpha/)).toBeNull();
  });

  it("shows the second details read though the first answers after it", async () => {
    const movie = item("movie", { parsedTitle: "Sprite Fright" });
    let saved: ReturnType<typeof state> | undefined;
    const { model, hold, asked } = await gated({
      [`GET /items/${movie.id}`]: movie,
      [`GET /profiles/${PROFILE}/watch-state/${movie.id}`]: () => saved ?? notFound(),
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": page([]),
    });
    renderScreen(model, <DetailScreen params={{ id: movie.id }} />);
    await screen.findByRole("button", { name: "Play" });

    saved = state(movie.id, { positionMs: 60_000 });
    const first = hold(/\/related$/);
    act(() => model.announce({ id: movie.id }));
    await asked();
    saved = undefined;
    const second = hold(/\/related$/);
    act(() => model.announce({ id: movie.id }));
    await asked();

    await second();
    await first();
    expect(screen.getByRole("button", { name: "Play" })).toBeTruthy();
    expect(screen.queryByRole("button", { name: "Resume" })).toBeNull();
  });

  it("shows the second library read though the first answers after it", async () => {
    const [alpha, bravo] = ["Alpha", "Bravo"].map((t) => item("movie", { parsedTitle: t }));
    let titles: unknown[] = [];
    const { model, hold, asked } = await gated({
      "GET /items": () => (titles.length ? page(titles) : new Response("boom", { status: 500 })),
      [`GET /profiles/${PROFILE}/watch-state`]: page([]),
    });
    renderScreen(model, <LibraryScreen params={{ library: "movies" }} />);
    await screen.findByText("Your library isn’t available right now.");
    const retry = () => fireEvent.click(screen.getByRole("button", { name: "Try again" }));

    titles = [alpha];
    const first = hold(/\/items$/);
    retry();
    await asked();
    titles = [alpha, bravo];
    const second = hold(/\/items$/);
    retry();
    await asked();

    await second();
    await screen.findByLabelText(/^Bravo/);
    await first();
    expect(screen.getByLabelText(/^Bravo/)).toBeTruthy();
  });
});
