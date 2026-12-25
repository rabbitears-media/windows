import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { Shell } from "../src/desktop/shell";
import { ModelProvider } from "../src/shared/ui/model-context";
import { PROFILE, browsing, item, notFound } from "./support";

const movie = item("movie", { parsedTitle: "Sprite Fright" });

async function shell() {
  const { model } = await browsing({
    "GET /libraries": { items: [{ id: "l1", kind: "movies", name: "Movies" }] },
    [`GET /profiles/${PROFILE}/home`]: {
      rows: [{ kind: "recently_added", entries: [{ item: movie }] }],
    },
    [`GET /items/${movie.id}`]: movie,
    [`GET /profiles/${PROFILE}/watch-state/${movie.id}`]: () => notFound(),
    [`GET /items/${movie.id}/related`]: { collections: [] },
    "GET /media-files": { items: [] },
    "GET /search": () => new Promise(() => {}),
    "POST /playback/sessions": () => new Promise(() => {}),
  });
  render(
    <ModelProvider model={model}>
      <Shell />
    </ModelProvider>,
  );
  await screen.findByRole("button", { name: "Sprite Fright" });
  // The sections come from their own request, which may answer after Home's.
  await waitFor(() =>
    expect(screen.getByRole("navigation", { name: "Sections" }).textContent).toContain("Movies"),
  );
}

const key = (k: string, o: KeyboardEventInit = {}) =>
  act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { key: k, ...o })));

const toolbarTitle = () => document.querySelector(".page-title")?.textContent;

afterEach(cleanup);

describe("Shell", () => {
  it("goes back from a pushed page on Backspace, but not while typing in Search", async () => {
    await shell();
    fireEvent.click(screen.getByRole("button", { name: "Sprite Fright" }));
    await screen.findByRole("button", { name: "Play" });
    await waitFor(() => expect(toolbarTitle()).toBe("Sprite Fright"));
    const field = screen.getByRole("textbox", { name: "Search" });
    field.focus();
    await key("Backspace");
    expect(screen.queryByRole("button", { name: "Play" })).toBeTruthy();
    field.blur();
    await key("Backspace");
    expect(screen.queryByRole("button", { name: "Play" })).toBeNull();
    expect(toolbarTitle()).toBe("Home");
  });

  it("focuses Search on Ctrl+F, and opens the results as it is typed in", async () => {
    await shell();
    await key("f", { ctrlKey: true });
    const field = screen.getByRole("textbox", { name: "Search" });
    expect(document.activeElement).toBe(field);
    fireEvent.change(field, { target: { value: "spr" } });
    expect(toolbarTitle()).toBe("Search");
    expect(screen.getByRole("button", { name: "Back to Home" })).toBeTruthy();
  });

  it("opens a section with Ctrl and its number, and lists the shortcuts on ?", async () => {
    await shell();
    await key("2", { ctrlKey: true });
    expect(toolbarTitle()).toBe("Movies");
    await key("?", { shiftKey: true });
    const sheet = screen.getByRole("dialog", { name: "Keyboard shortcuts" });
    expect(sheet.textContent).toContain("Play or pause");
    await key("Escape");
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("opens a section with Ctrl and its number the moment the section is drawn", async () => {
    let answer!: () => void;
    const answered = new Promise<void>((r) => (answer = r));
    const libraries = JSON.stringify({ items: [{ id: "l1", kind: "movies", name: "Movies" }] });
    const { model } = await browsing({
      // The sections come only once answer is called.
      "GET /libraries": () =>
        new Response(
          new ReadableStream({
            async start(body) {
              await answered;
              body.enqueue(new TextEncoder().encode(libraries));
              body.close();
            },
          }),
          { headers: { "Content-Type": "application/json" } },
        ),
      [`GET /profiles/${PROFILE}/home`]: { rows: [] },
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    const sidebar = screen.getByRole("navigation", { name: "Sections" });
    // A mutation is seen once React has drawn the sections, before it runs their effects.
    const watcher = new MutationObserver(() => {
      if (!sidebar.textContent?.includes("Movies")) return;
      watcher.disconnect();
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "2", ctrlKey: true }));
    });
    watcher.observe(sidebar, { childList: true, subtree: true, characterData: true });
    answer();
    await waitFor(() => expect(toolbarTitle()).toBe("Movies"));
  });

  it("gives the player the whole window", async () => {
    await shell();
    fireEvent.click(screen.getByRole("button", { name: "Sprite Fright" }));
    fireEvent.click(await screen.findByRole("button", { name: "Play" }));
    expect(document.querySelector("video")).toBeTruthy();
    expect(screen.queryByRole("navigation", { name: "Sections" })).toBeNull();
    expect(screen.queryByRole("textbox", { name: "Search" })).toBeNull();
  });
});
