import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { Shell } from "../src/xbox/shell";
import { browsing, json, page, type Answer } from "./support";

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

const tabs = () => screen.getAllByRole("tab", { hidden: true }).map((t) => t.textContent?.trim());

async function shell(libraries: Answer) {
  startFocus();
  const { model } = await browsing({ "GET /libraries": libraries });
  render(
    <ModelProvider model={model}>
      <Shell />
    </ModelProvider>,
  );
  return model;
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

  it("keep the kinds read before when the libraries cannot be read again", async () => {
    let failing = false;
    const model = await shell(() =>
      failing
        ? json({ message: "boom" }, 500)
        : page([{ id: "l1", kind: "movies", name: "Movies" }]),
    );
    await waitFor(() => expect(tabs()).toEqual(["Home", "Movies", "Search"]));
    const fail = vi.spyOn(model, "fail");
    failing = true;
    act(() => model.announce());
    await waitFor(() => expect(fail).toHaveBeenCalledWith("shell.libraries", expect.anything()));
    expect(tabs()).toEqual(["Home", "Movies", "Search"]);
  });

  it("stay on Home when a library that vanished while its tab showed returns", async () => {
    let kinds = ["tv", "movies"];
    const model = await shell(() => page(kinds.map((kind) => ({ id: kind, kind, name: kind }))));
    await waitFor(() => expect(tabs()).toEqual(["Home", "TV", "Movies", "Search"]));
    fireEvent.click(screen.getByRole("tab", { name: "TV", hidden: true }));
    const selected = () => screen.getByRole("tab", { selected: true, hidden: true }).textContent;
    expect(selected()).toBe("TV");
    kinds = ["movies"];
    act(() => model.announce());
    await waitFor(() => expect(tabs()).toEqual(["Home", "Movies", "Search"]));
    expect(selected()).toBe("Home");
    kinds = ["tv", "movies"];
    act(() => model.announce());
    await waitFor(() => expect(tabs()).toEqual(["Home", "TV", "Movies", "Search"]));
    expect(selected()).toBe("Home");
  });
});
