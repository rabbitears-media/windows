import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { Shell } from "../src/xbox/shell";
import { browsing, json, page } from "./support";

vi.mock("../src/xbox/routes", () => {
  const screen = () => null;
  return {
    TABS: [
      { key: "home", title: "Home", screen },
      { key: "tv", title: "TV", library: "tv", screen },
      { key: "movies", title: "Movies", library: "movies", screen },
      { key: "search", title: "Search", screen },
    ],
    ROUTES: {},
  };
});

afterEach(cleanup);

const tabs = () => screen.getAllByRole("tab", { hidden: true }).map((t) => t.textContent?.trim());

async function shell(libraries: unknown) {
  startFocus();
  const { model } = await browsing({ "GET /libraries": () => libraries });
  render(
    <ModelProvider model={model}>
      <Shell />
    </ModelProvider>,
  );
}

describe("the tabs", () => {
  it("keep TV and Movies when the libraries cannot be read, as their screens say so", async () => {
    await shell(json({ message: "boom" }, 500));
    await waitFor(() => expect(tabs()).toEqual(["Home", "TV", "Movies", "Search"]));
  });

  it("show only the kinds the household has when the libraries are read", async () => {
    await shell(page([{ id: "l1", kind: "movies", name: "Movies" }]));
    await waitFor(() => expect(tabs()).toEqual(["Home", "Movies", "Search"]));
  });
});
