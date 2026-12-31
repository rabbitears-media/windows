import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { ROUTES } from "../src/desktop/routes";
import { Shell } from "../src/desktop/shell";
import { ModelProvider } from "../src/shared/ui/model-context";
import { PROFILE, browsing, item, notFound, state, stubGrid } from "./support";

const movie = item("movie", { parsedTitle: "Sprite Fright" });
/** The card's name: its watch mark, then its title. */
const CARD = "Unwatched Sprite Fright";

async function shell() {
  const s = await browsing({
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
    <ModelProvider model={s.model}>
      <Shell />
    </ModelProvider>,
  );
  await screen.findByRole("button", { name: CARD });
  // The sections come from their own request, which may answer after Home's.
  await waitFor(() =>
    expect(screen.getByRole("navigation", { name: "Sections" }).textContent).toContain("Movies"),
  );
  return s;
}

const key = (k: string, o: KeyboardEventInit = {}) =>
  act(async () => void window.dispatchEvent(new KeyboardEvent("keydown", { key: k, ...o })));

const toolbarTitle = () => document.querySelector(".page-title")?.textContent;

describe("Shell", () => {
  it("goes back from a pushed page on Backspace, but not while typing in Search", async () => {
    await shell();
    fireEvent.click(screen.getByRole("button", { name: CARD }));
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

  it("returns to the page under the results when Search is cleared", async () => {
    await shell();
    const field = screen.getByRole("textbox", { name: "Search" }) as HTMLInputElement;
    fireEvent.change(field, { target: { value: "s" } });
    expect(toolbarTitle()).toBe("Search");
    fireEvent.change(field, { target: { value: "" } });
    expect(toolbarTitle()).toBe("Home");
    expect(screen.queryByRole("button", { name: /^Back to/ })).toBeNull();
  });

  it("empties Search when its results are left by Back or by another section", async () => {
    await shell();
    const field = screen.getByRole("textbox", { name: "Search" }) as HTMLInputElement;
    fireEvent.change(field, { target: { value: "spr" } });
    fireEvent.click(screen.getByRole("button", { name: "Back to Home" }));
    expect(field.value).toBe("");
    fireEvent.change(field, { target: { value: "spr" } });
    expect(field.value).toBe("spr");
    await key("2", { ctrlKey: true });
    expect(field.value).toBe("");
  });

  it("labels Back with the page it returns to, not the section", async () => {
    await shell();
    fireEvent.click(screen.getByRole("button", { name: CARD }));
    await waitFor(() => expect(toolbarTitle()).toBe("Sprite Fright"));
    fireEvent.change(screen.getByRole("textbox", { name: "Search" }), { target: { value: "s" } });
    const back = await screen.findByRole("button", { name: "Back to Sprite Fright" });
    expect(back.textContent?.trim()).toBe("Sprite Fright");
    fireEvent.click(back);
    expect(screen.getByRole("button", { name: "Back to Home" }).textContent?.trim()).toBe("Home");
  });

  it("goes forward again to a page left by Back, until another page is opened", async () => {
    await shell();
    fireEvent.click(screen.getByRole("button", { name: CARD }));
    await waitFor(() => expect(toolbarTitle()).toBe("Sprite Fright"));
    await key("ArrowLeft", { altKey: true });
    expect(toolbarTitle()).toBe("Home");
    await key("ArrowRight", { altKey: true });
    await waitFor(() => expect(toolbarTitle()).toBe("Sprite Fright"));
    await key("ArrowRight", { altKey: true });
    expect(toolbarTitle()).toBe("Sprite Fright");

    await key("ArrowLeft", { altKey: true });
    await key("2", { ctrlKey: true });
    await key("ArrowRight", { altKey: true });
    expect(toolbarTitle()).toBe("Movies");

    await key("1", { ctrlKey: true });
    fireEvent.click(screen.getByRole("button", { name: CARD }));
    await key("ArrowLeft", { altKey: true });
    fireEvent.change(screen.getByRole("textbox", { name: "Search" }), { target: { value: "s" } });
    await key("ArrowRight", { altKey: true });
    expect(toolbarTitle()).toBe("Search");
  });

  it("keeps each section's pages, and those gone back over, while another is chosen", async () => {
    await shell();
    const row = (name: string) =>
      within(screen.getByRole("navigation", { name: "Sections" })).getByRole("button", { name });
    fireEvent.click(screen.getByRole("button", { name: CARD }));
    await waitFor(() => expect(toolbarTitle()).toBe("Sprite Fright"));
    fireEvent.change(screen.getByRole("textbox", { name: "Search" }), { target: { value: "s" } });
    await key("ArrowLeft", { altKey: true });
    expect(toolbarTitle()).toBe("Sprite Fright");
    expect(row("Home").getAttribute("aria-current")).toBe("page");

    fireEvent.click(row("Movies"));
    expect(toolbarTitle()).toBe("Movies");
    expect(row("Home").getAttribute("aria-current")).toBeNull();
    expect(row("Movies").getAttribute("aria-current")).toBe("page");

    fireEvent.click(row("Home"));
    await waitFor(() => expect(toolbarTitle()).toBe("Sprite Fright"));
    expect(screen.getByRole("button", { name: "Back to Home" })).toBeTruthy();
    await key("ArrowRight", { altKey: true });
    expect(toolbarTitle()).toBe("Search");

    // The section in view chosen again goes back to its first page.
    fireEvent.click(row("Home"));
    expect(toolbarTitle()).toBe("Home");
    expect(screen.queryByRole("button", { name: /^Back to/ })).toBeNull();
  });

  it("names the sidebar's profile button by the profile's name, not its monogram", async () => {
    await shell();
    const sidebar = screen.getByRole("navigation", { name: "Sections" });
    const profile = within(sidebar).getByRole("button", { name: "Avery" });
    expect(profile.getAttribute("title")).toBe("Switch profile");
  });

  it("goes forward on the mouse's forward button", async () => {
    await shell();
    fireEvent.click(screen.getByRole("button", { name: CARD }));
    await waitFor(() => expect(toolbarTitle()).toBe("Sprite Fright"));
    fireEvent.mouseUp(window, { button: 3 });
    expect(toolbarTitle()).toBe("Home");
    fireEvent.mouseUp(window, { button: 4 });
    await waitFor(() => expect(toolbarTitle()).toBe("Sprite Fright"));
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
    fireEvent.click(screen.getByRole("button", { name: CARD }));
    fireEvent.click(await screen.findByRole("button", { name: "Play" }));
    expect(document.querySelector("video")).toBeTruthy();
    expect(screen.queryByRole("navigation", { name: "Sections" })).toBeNull();
    expect(screen.queryByRole("textbox", { name: "Search" })).toBeNull();
  });

  it("leaves a player that fails to draw for the page under it, and says so", async () => {
    const { model } = await shell();
    const player = ROUTES.player;
    ROUTES.player = () => {
      throw new Error("bad track");
    };
    try {
      fireEvent.click(screen.getByRole("button", { name: CARD }));
      fireEvent.click(await screen.findByRole("button", { name: "Play" }));
      await waitFor(() => expect(model.notice).toBe("Couldn’t play it."));
      expect(screen.getByRole("navigation", { name: "Sections" })).toBeTruthy();
      expect(toolbarTitle()).toBe("Sprite Fright");
      expect(screen.queryByText("bad track")).toBeNull();
    } finally {
      ROUTES.player = player;
    }
  });
});

describe("Shell's focus", () => {
  // A click puts focus on the button it presses; the test's click does not. A browser lets go of
  // focus in what is hidden under the page; jsdom does not.
  const open = async () => {
    const card = screen.getByRole("button", { name: CARD });
    card.focus();
    fireEvent.click(card);
    await screen.findByRole("button", { name: "Play" });
    card.blur();
  };

  it("returns to the card that opened a page on Backspace", async () => {
    await shell();
    await open();
    await key("Backspace");
    expect(document.activeElement).toBe(screen.getByRole("button", { name: CARD }));
  });

  it("returns to the card that opened a page on the toolbar's Back, which goes with the page", async () => {
    await shell();
    await open();
    screen.getByRole("button", { name: "Back to Home" }).focus();
    fireEvent.click(screen.getByRole("button", { name: "Back to Home" }));
    expect(document.activeElement).toBe(screen.getByRole("button", { name: CARD }));
  });

  it("returns to the control that opened the sheet of shortcuts, on Escape and on Done", async () => {
    await shell();
    const card = screen.getByRole("button", { name: CARD });
    card.focus();
    await key("?", { shiftKey: true });
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "Done" }));
    await key("Escape");
    expect(document.activeElement).toBe(card);
    await key("?", { shiftKey: true });
    fireEvent.click(screen.getByRole("button", { name: "Done" }));
    expect(document.activeElement).toBe(card);
  });

  it("falls to the page, not the window, on Ctrl+R, which draws the page anew", async () => {
    await shell();
    await open();
    screen.getByRole("button", { name: "Play" }).focus();
    await key("r", { ctrlKey: true });
    await screen.findByRole("button", { name: "Play" });
    const page = screen.getByRole("button", { name: "Play" }).closest(".content");
    expect(document.activeElement).toBe(page);
  });

  it("does not take focus from the sidebar when a section is chosen again", async () => {
    await shell();
    const card = screen.getByRole("button", { name: CARD });
    card.focus();
    fireEvent.click(screen.getByRole("button", { name: "Movies" }));
    const home = screen.getByRole("button", { name: /^Home/ });
    home.focus();
    fireEvent.click(home);
    expect(document.activeElement).toBe(home);
  });
});

describe("Shell's pages under a pushed page", () => {
  const SESSION = "0190a000-0000-7000-8000-000000000d07";
  const STATES = `/profiles/${PROFILE}/watch-state`;
  const HOME = `/profiles/${PROFILE}/home`;
  const stream = {
    sessionId: SESSION,
    mediaFileId: "0190a000-0000-7000-8000-000000000d09",
    entry: {
      position: 0,
      verdict: "direct_play",
      videoAction: "copy",
      audioAction: "copy",
      subtitleAction: "none",
      bad: false,
    },
    streamUrl: "/api/v2/streams/k/0/file",
    streamKind: "file",
    positionMs: 60_000,
    negotiated: { verdict: "direct_play", width: 1920, height: 1080, bitrate: 8e6 },
    rungs: [],
    sidecars: [],
  };

  it("are kept: Back shows them again, read again only for what played", async () => {
    let w = state(movie.id, { positionMs: 60_000 });
    const { model, calls, to } = await browsing({
      "GET /libraries": { items: [{ id: "l1", kind: "movies", name: "Movies" }] },
      [`GET ${HOME}`]: { rows: [{ kind: "recently_added", entries: [{ item: movie }] }] },
      [`GET /items/${movie.id}`]: movie,
      [`GET ${STATES}/${movie.id}`]: () => w,
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": { items: [] },
      "POST /playback/sessions": () => new Response(JSON.stringify(stream), { status: 201 }),
      [`DELETE /playback/sessions/${SESSION}`]: null,
      [`PUT /playback/sessions/${SESSION}/position`]: null,
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    const requests = () => calls.map((c) => `${c.method} ${c.path}`);
    fireEvent.click(await screen.findByRole("button", { name: CARD }));
    await screen.findByRole("button", { name: "Resume" });
    let before = requests().length;
    fireEvent.click(screen.getByRole("button", { name: "Back to Home" }));
    expect(screen.getByRole("button", { name: CARD })).toBeTruthy();
    await new Promise((r) => setTimeout(r, 50));
    expect(requests().slice(before)).toEqual([]);

    fireEvent.click(screen.getByRole("button", { name: CARD }));
    const resume = await screen.findByRole("button", { name: "Resume" });
    fireEvent.click(resume);
    await waitFor(() => expect(document.querySelector("video")?.getAttribute("src")).toBeTruthy());
    before = requests().length;
    w = state(movie.id, { watched: true });
    await key("Escape");
    await screen.findByRole("button", { name: "Play" });
    expect(screen.getByRole("button", { name: "Play" })).toBe(resume);
    expect(toolbarTitle()).toBe("Sprite Fright");
    const afterPlayer = requests().slice(before);
    expect(afterPlayer).toContain(`DELETE /playback/sessions/${SESSION}`);
    expect(afterPlayer.filter((r) => r === `GET /items/${movie.id}`)).toHaveLength(1);
    expect(to(HOME)).toHaveLength(1);

    fireEvent.click(screen.getByRole("button", { name: "Back to Home" }));
    await waitFor(() => expect(to(HOME)).toHaveLength(2));
    await new Promise((r) => setTimeout(r, 50));
    expect(to(HOME)).toHaveLength(2);
  });

  it("are kept on Ctrl+R, which draws only the page shown anew", async () => {
    const { to } = await shell();
    fireEvent.click(screen.getByRole("button", { name: CARD }));
    await screen.findByRole("button", { name: "Play" });
    await key("r", { ctrlKey: true });
    await waitFor(() => expect(to(`/items/${movie.id}`)).toHaveLength(2));
    await screen.findByRole("button", { name: "Play" });
    expect(to(HOME)).toHaveLength(1);
  });

  it("leave a library reading again only the title marked watched", async () => {
    const other = item("movie", { parsedTitle: "Charge" });
    const { calls } = await browsing({
      "GET /libraries": { items: [{ id: "l1", kind: "movies", name: "Movies" }] },
      [`GET ${HOME}`]: { rows: [] },
      "GET /items": { items: [movie, other] },
      [`GET ${STATES}`]: { items: [] },
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}`]: movie,
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": { items: [] },
      [`PUT ${STATES}/batch`]: null,
    }).then((s) => {
      render(
        <ModelProvider model={s.model}>
          <Shell />
        </ModelProvider>,
      );
      return s;
    });
    const requests = () => calls.map((c) => `${c.method} ${c.path}`);
    await waitFor(() =>
      expect(screen.getByRole("navigation", { name: "Sections" }).textContent).toContain("Movies"),
    );
    await key("2", { ctrlKey: true });
    fireEvent.click(await screen.findByRole("button", { name: CARD }));
    fireEvent.click(await screen.findByRole("button", { name: "Mark as watched" }));
    await waitFor(() => expect(requests()).toContain(`PUT ${STATES}/batch`));
    const shown = requests().length;
    fireEvent.click(screen.getByRole("button", { name: "Back to Movies" }));
    await waitFor(() => expect(requests().slice(shown)).toEqual([`GET ${STATES}/${movie.id}`]));
    await new Promise((r) => setTimeout(r, 50));
    expect(requests().slice(shown)).toEqual([`GET ${STATES}/${movie.id}`]);
  });
});

describe("Shell's sections", () => {
  const STATES = `/profiles/${PROFILE}/watch-state`;
  const HOME = `/profiles/${PROFILE}/home`;
  const other = item("movie", { parsedTitle: "Charge" });

  async function sections() {
    const s = await browsing({
      "GET /libraries": { items: [{ id: "l1", kind: "movies", name: "Movies" }] },
      [`GET ${HOME}`]: { rows: [] },
      "GET /items": { items: [movie, other] },
      [`GET ${STATES}`]: { items: [] },
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
    });
    render(
      <ModelProvider model={s.model}>
        <Shell />
      </ModelProvider>,
    );
    await waitFor(() =>
      expect(screen.getByRole("navigation", { name: "Sections" }).textContent).toContain("Movies"),
    );
    await key("2", { ctrlKey: true });
    const card = await screen.findByRole("button", { name: CARD });
    return { ...s, card };
  }

  it("keep a library visited, as it was, when another section is chosen and Movies again", async () => {
    const { to, card } = await sections();
    await key("1", { ctrlKey: true });
    expect(card.closest(".content")?.getAttribute("style")).toContain("display: none");
    await key("2", { ctrlKey: true });
    await new Promise((r) => setTimeout(r, 50));
    expect(screen.getByRole("button", { name: CARD })).toBe(card);
    expect(to("/items")).toHaveLength(1);
    expect(to(STATES)).toHaveLength(1);
  });

  it("read Home again on each visit, as it holds no more than one read", async () => {
    const { to } = await sections();
    expect(to(HOME)).toHaveLength(1);
    await key("1", { ctrlKey: true });
    await waitFor(() => expect(to(HOME)).toHaveLength(2));
  });

  it("do nothing while hidden, and read only the title changed once shown", async () => {
    const { model, calls, to } = await sections();
    await key("1", { ctrlKey: true });
    await waitFor(() => expect(to(HOME)).toHaveLength(2));
    // Home, shown, reads the change; Movies, hidden, must not.
    const requests = () =>
      calls.map((c) => `${c.method} ${c.path}`).filter((r) => !r.endsWith("/home"));
    const before = requests().length;
    model.announce({ id: movie.id });
    await new Promise((r) => setTimeout(r, 50));
    expect(requests().slice(before)).toEqual([]);
    await key("2", { ctrlKey: true });
    await waitFor(() => expect(requests().slice(before)).toEqual([`GET ${STATES}/${movie.id}`]));
  });

  it("read a library visited whole again once shown after a change to anything", async () => {
    const { model, to } = await sections();
    await key("1", { ctrlKey: true });
    model.announce();
    await new Promise((r) => setTimeout(r, 50));
    expect(to("/items")).toHaveLength(1);
    await key("2", { ctrlKey: true });
    await waitFor(() => expect(to("/items")).toHaveLength(2));
  });

  it("follow the server's libraries after a change to anything", async () => {
    let kinds = ["movies"];
    const { model } = await browsing({
      "GET /libraries": () => ({ items: kinds.map((kind) => ({ id: kind, kind, name: kind })) }),
      [`GET ${HOME}`]: { rows: [] },
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    const sidebar = screen.getByRole("navigation", { name: "Sections" });
    await waitFor(() => expect(sidebar.textContent).toContain("Movies"));
    kinds = ["tv"];
    act(() => model.announce());
    await waitFor(() => expect(sidebar.textContent).toContain("TV"));
    expect(sidebar.textContent).not.toContain("Movies");
  });

  it("follow a library added on the server as its scan is heard", async () => {
    let kinds = ["movies"];
    let scanned = () => {};
    const { model } = await browsing({
      "GET /libraries": () => ({ items: kinds.map((kind) => ({ id: kind, kind, name: kind })) }),
      [`GET ${HOME}`]: { rows: [] },
      "GET /events": (c) =>
        !c.query.has("after")
          ? { cursor: "0", resync: false, events: [] }
          : c.query.get("after") === "0"
            ? new Promise<void>((r) => (scanned = r)).then(() => ({
                cursor: "1",
                resync: false,
                events: [{ kind: "library", libraryId: "tv" }],
              }))
            : new Promise(() => {}),
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    const sidebar = screen.getByRole("navigation", { name: "Sections" });
    await waitFor(() => expect(sidebar.textContent).toContain("Movies"));
    kinds = ["movies", "tv"];
    scanned();
    await waitFor(() => expect(sidebar.textContent).toContain("TV"));
  });

  it("follow the server's libraries on Ctrl+R", async () => {
    let kinds = ["movies"];
    const { model } = await browsing({
      "GET /libraries": () => ({ items: kinds.map((kind) => ({ id: kind, kind, name: kind })) }),
      [`GET ${HOME}`]: { rows: [] },
      "GET /items": { items: [] },
      [`GET ${STATES}`]: { items: [] },
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    const sidebar = screen.getByRole("navigation", { name: "Sections" });
    await waitFor(() => expect(sidebar.textContent).toContain("Movies"));
    expect(sidebar.textContent).not.toContain("TV");
    kinds = ["tv"];
    await key("r", { ctrlKey: true });
    await waitFor(() => expect(sidebar.textContent).toContain("TV"));
    expect(sidebar.textContent).not.toContain("Movies");
  });

  it("send the window Home, with no pages kept, when Ctrl+R finds the library in view gone", async () => {
    let kinds = ["movies"];
    const { model } = await browsing({
      "GET /libraries": () => ({ items: kinds.map((kind) => ({ id: kind, kind, name: kind })) }),
      [`GET ${HOME}`]: { rows: [] },
      "GET /items": { items: [movie, other] },
      [`GET ${STATES}`]: { items: [] },
      [`GET ${STATES}/${movie.id}`]: () => notFound(),
      [`GET /items/${movie.id}`]: movie,
      [`GET /items/${movie.id}/related`]: { collections: [] },
      "GET /media-files": { items: [] },
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    const sidebar = screen.getByRole("navigation", { name: "Sections" });
    await waitFor(() => expect(sidebar.textContent).toContain("Movies"));
    await key("2", { ctrlKey: true });
    fireEvent.click(await screen.findByRole("button", { name: CARD }));
    await screen.findByRole("button", { name: "Back to Movies" });
    kinds = [];
    await key("r", { ctrlKey: true });
    await waitFor(() => expect(sidebar.textContent).not.toContain("Movies"));
    expect(screen.queryByRole("button", { name: /^Back to/ })).toBeNull();
    expect(toolbarTitle()).toBe("Home");
    expect(screen.getByRole("button", { name: "Home" }).getAttribute("aria-current")).toBe("page");
    // The library back, its section starts again as a first visit.
    kinds = ["movies"];
    await key("r", { ctrlKey: true });
    await waitFor(() => expect(sidebar.textContent).toContain("Movies"));
    expect(screen.queryByRole("button", { name: /^Back to/ })).toBeNull();
    expect(toolbarTitle()).toBe("Home");
  });

  it("show a library returned to at its scroll with the rows there, not those at the top", async () => {
    const all = Array.from({ length: 100 }, (_, i) =>
      item("movie", {
        parsedTitle: `M${String(i).padStart(3, "0")}`,
        addedAt: new Date(Date.UTC(2026, 0, 1) - i * 60_000).toISOString(),
      }),
    );
    const s = await browsing({
      "GET /libraries": { items: [{ id: "l1", kind: "movies", name: "Movies" }] },
      [`GET ${HOME}`]: { rows: [] },
      "GET /items": { items: all },
      [`GET ${STATES}`]: { items: [] },
    });
    // The scroller's offset, which a browser loses as it is hidden.
    let scrolled = 0;
    const undo = stubGrid(() => scrolled);
    try {
      render(
        <ModelProvider model={s.model}>
          <Shell />
        </ModelProvider>,
      );
      await waitFor(() =>
        expect(screen.getByRole("navigation", { name: "Sections" }).textContent).toContain(
          "Movies",
        ),
      );
      await key("2", { ctrlKey: true });
      const first = await screen.findByText("M000");
      const box = first.closest<HTMLElement>(".content")!;
      Object.defineProperty(box, "scrollTop", {
        configurable: true,
        get: () => scrolled,
        set: (v: number) => (scrolled = v),
      });
      scrolled = 12 * 240;
      await act(() => void fireEvent.scroll(box));
      const names = () => [...box.querySelectorAll(".tile-title")].map((t) => t.textContent);
      const kept = screen.getByText("M072");
      expect(names()).toContain("M072");
      expect(names()).not.toContain("M000");

      await key("1", { ctrlKey: true });
      scrolled = 0;
      await key("2", { ctrlKey: true });
      expect(scrolled).toBe(12 * 240);
      expect(names()).not.toContain("M000");
      expect(screen.getByText("M072")).toBe(kept);
    } finally {
      undo();
    }
  });

  it("draw only the section shown anew on Ctrl+R", async () => {
    const { to } = await sections();
    await key("1", { ctrlKey: true });
    await key("r", { ctrlKey: true });
    await waitFor(() => expect(to(HOME)).toHaveLength(3));
    expect(to("/items")).toHaveLength(1);
    await key("2", { ctrlKey: true });
    await key("r", { ctrlKey: true });
    await waitFor(() => expect(to("/items")).toHaveLength(2));
    await key("1", { ctrlKey: true });
    await key("2", { ctrlKey: true });
    await new Promise((r) => setTimeout(r, 50));
    expect(to("/items")).toHaveLength(2);
  });
});
