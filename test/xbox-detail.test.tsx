// A movie's Xbox details page: its Edition pick beside Play, as tvOS's.
import { cleanup, fireEvent, screen } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { DetailScreen } from "../src/xbox/screens/detail";
import { PROFILE, browsing, item, notFound, page, renderScreen, state } from "./support";

const STATES = `/profiles/${PROFILE}/watch-state`;

const cut = (name: string, isDefault: boolean, id: string) => ({
  id,
  name,
  isDefault,
  runtimeMs: 7_200_000,
  copies: [{ mediaFileId: `f-${id}`, quality: "1080p" }],
});

async function movieOf(
  editions: ReturnType<typeof cut>[],
  saved?: { positionMs: number; editionId: string },
) {
  const movie = item("movie", { parsedTitle: "Sprite Fright", editions });
  const { model } = await browsing({
    [`GET /items/${movie.id}`]: movie,
    [`GET ${STATES}/${movie.id}`]: saved ? state(movie.id, saved) : () => notFound(),
    [`GET /items/${movie.id}/related`]: { collections: [] },
    "GET /media-files": page([]),
  });
  return { movie, ...renderScreen(model, <DetailScreen params={{ id: movie.id }} />) };
}

const press = (name: string) => fireEvent.click(screen.getByRole("button", { name }));

afterEach(cleanup);

describe("DetailScreen edition choice", () => {
  it("plays the edition picked, offering Resume only for the one the position was saved in", async () => {
    const { movie, pushes } = await movieOf(
      [cut("Theatrical", true, "e1"), cut("Extended", false, "e2")],
      { positionMs: 60_000, editionId: "e2" },
    );
    const edition = await screen.findByRole("button", { name: "Edition" });
    expect(edition.textContent?.trim()).toBe("Extended");
    expect(screen.getByRole("button", { name: "Resume" })).toBeTruthy();
    press("Edition");
    expect(screen.getAllByRole("button", { name: /·/ }).map((b) => b.textContent?.trim())).toEqual([
      "Theatrical · 2h · 1080p",
      "Extended · 2h · 1080p",
    ]);
    press("Theatrical · 2h · 1080p");
    expect(screen.queryByRole("button", { name: /·/ })).toBeNull();
    expect(edition.textContent?.trim()).toBe("Theatrical");
    expect(screen.queryByRole("button", { name: "Resume" })).toBeNull();
    press("Play");
    expect(pushes).toEqual([
      { route: "player", params: { id: movie.id, positionMs: "0", edition: "e1" } },
    ]);
  });

  it("offers no choice for a title of one edition", async () => {
    await movieOf([cut("Theatrical", true, "e1")]);
    await screen.findByRole("button", { name: "Play" });
    expect(screen.queryByRole("button", { name: "Edition" })).toBeNull();
  });
});
