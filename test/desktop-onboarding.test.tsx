import { Reporter } from "@rabbit-ears/core/report";
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { App } from "../src/desktop/app";
import { AppModel } from "../src/shared/app/model";
import { ModelProvider } from "../src/shared/ui/model-context";
import { fakeServer, json, type Answer } from "./support";

/** The desktop app on the fake server routes make, each answer waiting for what held gives it. */
function app(
  routes: Record<string, Answer> = {},
  held: Promise<void> | ((req: Request) => Promise<void>) = Promise.resolve(),
  kept = new Map<string, string>(),
) {
  const server = fakeServer(routes);
  const model = new AppModel({
    storage: { get: (k) => kept.get(k), set: (k, v) => (v ? kept.set(k, v) : kept.delete(k)) },
    reporter: new Reporter(),
    fetch: (req) => (typeof held === "function" ? held(req) : held).then(() => server.fetch(req)),
    deviceModel: "Windows",
    client: "windows",
  });
  render(
    <ModelProvider model={model}>
      <App />
    </ModelProvider>,
  );
  return { model, ...server };
}

describe("launching with a kept sign-in", () => {
  it("says Loading… until the server answers, and no longer", async () => {
    let answer!: () => void;
    const answered = new Promise<void>((r) => (answer = r));
    const { model } = app(
      {
        "GET /me": {
          profiles: [{ id: "0190a000-0000-7000-8000-00000000000a", name: "Avery", hasPin: true }],
        },
      },
      answered,
      new Map([
        ["server", "http://s"],
        ["token", "t"],
      ]),
    );
    expect(model.phase.kind).toBe("starting");
    expect(screen.getByText("Loading…")).toBeTruthy();
    await act(async () => answer());
    await waitFor(() => expect(model.phase.kind).not.toBe("starting"));
    expect(screen.queryByText("Loading…")).toBeNull();
  });
});

describe("launching with a kept profile", () => {
  const profiles = [
    { id: "0190a000-0000-7000-8000-00000000000a", name: "Avery", hasPin: false },
    { id: "0190a000-0000-7000-8000-00000000000b", name: "Kit", hasPin: true },
  ];
  const launch = (last: string) =>
    app(
      {
        "GET /me": { profiles },
        [`POST /profiles/${last}/unlock`]: null,
        "POST /me/lock": null,
      },
      Promise.resolve(),
      new Map([
        ["server", "http://s"],
        ["token", "t"],
        ["last-profile", last],
      ]),
    );

  it("goes straight to browsing as the profile last used when it has no PIN", async () => {
    const { model, calls } = launch(profiles[0].id);
    await waitFor(() => expect(model.phase.kind).toBe("browsing"));
    expect(screen.queryByTestId("profile-Avery")).toBeNull();
    expect(calls.map((c) => c.key)).not.toContain("POST /me/lock");
  });

  it("shows Who's watching asking that profile's PIN when it has one, which Escape leaves for its button", async () => {
    const { model } = launch(profiles[1].id);
    await screen.findByText("Enter Kit’s PIN");
    expect(model.phase.kind).toBe("who");
    expect(document.activeElement).toBe(screen.getByLabelText("PIN"));
    fireEvent.keyDown(screen.getByLabelText("PIN"), { key: "Escape" });
    expect(screen.queryByLabelText("PIN")).toBeNull();
    expect(document.activeElement).toBe(screen.getByTestId("profile-Kit"));
  });
});

describe("signing in", () => {
  it("keeps the email and password typed while the server was checked", async () => {
    let answer!: () => void;
    const answered = new Promise<void>((r) => (answer = r));
    const { model } = app({ "GET /health": { status: "ok", version: "0.61.1" } }, answered);
    const server = await screen.findByRole("textbox", { name: "Server" });
    fireEvent.change(server, { target: { value: "media.lan" } });
    fireEvent.blur(server);
    fireEvent.change(screen.getByLabelText("Email"), { target: { value: "avery@example.com" } });
    fireEvent.change(screen.getByLabelText("Password"), { target: { value: "secret" } });
    await act(async () => answer());
    await waitFor(() => expect(model.phase.kind).toBe("sign-in"));
    expect(screen.getByLabelText("Email")).toHaveProperty("value", "avery@example.com");
    expect(screen.getByLabelText("Password")).toHaveProperty("value", "secret");
  });
});

describe("a server check overtaken by a newer one", () => {
  async function overlap(slow: (release: () => void, req: Request) => Promise<void>) {
    let release!: () => void;
    const slowed = new Promise<void>((r) => (release = r));
    const { model } = app({ "GET /health": { status: "ok", version: "0.61.1" } }, (req) =>
      req.url.includes("//a.lan") ? slow(release, req).then(() => slowed) : Promise.resolve(),
    );
    const server = await screen.findByRole("textbox", { name: "Server" });
    fireEvent.change(server, { target: { value: "a.lan" } });
    fireEvent.blur(server);
    fireEvent.change(server, { target: { value: "b.lan" } });
    fireEvent.blur(server);
    await waitFor(() => expect(model.phase.kind).toBe("sign-in"));
    return { model, release };
  }
  const chosen = (model: AppModel) =>
    model.phase.kind === "sign-in" ? model.phase.found.base : "";

  it("does not replace the newer server when it answers last", async () => {
    const { model, release } = await overlap(async () => {});
    await act(async () => release());
    await new Promise((r) => setTimeout(r, 20));
    expect(chosen(model)).toContain("b.lan");
    expect(screen.getByRole("textbox", { name: "Server" })).toHaveProperty("value", "b.lan");
  });

  it("does not show its failure over the newer server when it fails last", async () => {
    let fail!: () => void;
    const failing = new Promise<void>((_, r) => (fail = () => r(new Error("down"))));
    const { model } = await overlap(() => failing);
    await act(async () => fail());
    await new Promise((r) => setTimeout(r, 20));
    expect(chosen(model)).toContain("b.lan");
    expect(screen.queryByText(/No Rabbit Ears server answered/)).toBeNull();
  });
});

describe("signing in after the server field was edited", () => {
  it("checks the new server instead of signing in to the old one", async () => {
    const { model, calls } = app({ "GET /health": { status: "ok", version: "0.61.1" } });
    const server = await screen.findByRole("textbox", { name: "Server" });
    fireEvent.change(server, { target: { value: "media.lan" } });
    fireEvent.blur(server);
    await waitFor(() => expect(model.phase.kind).toBe("sign-in"));
    const health = () => calls.filter((c) => c.path === "/health").length;
    const checked = health();
    fireEvent.change(screen.getByLabelText("Email"), { target: { value: "avery@example.com" } });
    fireEvent.change(screen.getByLabelText("Password"), { target: { value: "secret" } });
    fireEvent.change(screen.getByRole("textbox", { name: "Server" }), {
      target: { value: "other.lan" },
    });
    fireEvent.submit(screen.getByRole("button", { name: "Sign in" }));
    await waitFor(() => expect(health()).toBeGreaterThan(checked));
    expect(calls.some((c) => c.path === "/auth/sign-in")).toBe(false);
  });
});

describe("signing in to a server typed as a URL", () => {
  it("signs in after the address was normalized by the check", async () => {
    const { model, calls } = app({ "GET /health": { status: "ok", version: "0.61.1" } });
    const server = await screen.findByRole("textbox", { name: "Server" });
    fireEvent.change(server, { target: { value: "https://Media.lan/" } });
    fireEvent.blur(server);
    await waitFor(() => expect(model.phase.kind).toBe("sign-in"));
    fireEvent.change(screen.getByLabelText("Email"), { target: { value: "avery@example.com" } });
    fireEvent.change(screen.getByLabelText("Password"), { target: { value: "secret" } });
    fireEvent.submit(screen.getByRole("button", { name: "Sign in" }));
    await waitFor(() => expect(calls.some((c) => c.path === "/auth/sign-in")).toBe(true));
  });

  it("leaves the default button enabled so Enter in the server field checks it", async () => {
    const { model } = app({ "GET /health": { status: "ok", version: "0.61.1" } });
    const server = await screen.findByRole("textbox", { name: "Server" });
    const button = screen.getByRole("button", { name: "Sign in" }) as HTMLButtonElement;
    expect(button.disabled).toBe(true);
    fireEvent.change(server, { target: { value: "media.lan" } });
    expect(button.disabled).toBe(false);
    fireEvent.submit(button);
    await waitFor(() => expect(model.phase.kind).toBe("sign-in"));
  });
});

describe("a PIN", () => {
  const KIT = { id: "0190a000-0000-7000-8000-00000000000b", name: "Kit", hasPin: true };
  const LEE = { id: "0190a000-0000-7000-8000-00000000000c", name: "Lee", hasPin: true };

  async function open(answer: Answer) {
    const world = app({ [`POST /profiles/${KIT.id}/unlock`]: answer });
    await act(() =>
      world.model.signedIn(
        { base: "http://s", encrypted: true, health: { version: "0.61.1", status: "ok" } } as never,
        { token: "t", me: { profiles: [KIT, LEE], account: { name: "Kit" } } } as never,
      ),
    );
    return world;
  }

  async function enter(answer: Answer) {
    const world = await open(answer);
    fireEvent.click(screen.getByTestId("profile-Kit"));
    fireEvent.change(screen.getByLabelText("PIN"), { target: { value: "1234" } });
    return world;
  }

  it("submits on the fourth digit, without a Continue button", async () => {
    const { calls } = await enter(() => null);
    await waitFor(() => expect(calls.filter((c) => c.path.endsWith("/unlock"))).toHaveLength(1));
    expect(calls.find((c) => c.path.endsWith("/unlock"))?.body).toEqual({ pin: "1234" });
    expect(screen.queryByRole("button", { name: "Continue" })).toBeNull();
  });

  it("focuses the PIN field again when a second profile is chosen", async () => {
    await open(() => null);
    fireEvent.click(screen.getByTestId("profile-Kit"));
    const lee = screen.getByTestId("profile-Lee");
    // A click puts focus on the button it presses.
    lee.focus();
    fireEvent.click(lee);
    await screen.findByText("Enter Lee’s PIN");
    expect(document.activeElement).toBe(screen.getByLabelText("PIN"));
  });

  it("gives focus back to the profile's button when the prompt is cancelled or Escaped", async () => {
    await open(() => null);
    const kit = screen.getByTestId("profile-Kit");
    // A click puts focus on the button it presses.
    kit.focus();
    fireEvent.click(kit);
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(document.activeElement).toBe(kit);
    kit.focus();
    fireEvent.click(kit);
    fireEvent.keyDown(screen.getByLabelText("PIN"), { key: "Escape" });
    expect(document.activeElement).toBe(kit);
  });

  it("does not submit before the fourth digit", async () => {
    const { calls } = await open(() => null);
    fireEvent.click(screen.getByTestId("profile-Kit"));
    fireEvent.change(screen.getByLabelText("PIN"), { target: { value: "123" } });
    await new Promise((r) => setTimeout(r, 20));
    expect(calls.some((c) => c.path.endsWith("/unlock"))).toBe(false);
  });

  it("cancels the prompt on Escape", async () => {
    await enter(() => json({ code: "forbidden", message: "wrong PIN" }, 403));
    await screen.findByText("Wrong PIN.");
    fireEvent.keyDown(screen.getByLabelText("PIN"), { key: "Escape" });
    expect(screen.queryByLabelText("PIN")).toBeNull();
  });

  it("marks a profile with a PIN as requiring one", async () => {
    await open(() => null);
    expect(screen.getByRole("button", { name: "Kit, PIN required" })).toBeTruthy();
    expect(screen.getByTestId("profile-Kit").querySelector("svg")).toBeTruthy();
  });

  it("says the profile is locked after too many wrong ones", async () => {
    await enter(() =>
      json({ code: "pin_locked", message: "too many wrong PINs; try again later" }, 403),
    );
    await screen.findByText("Too many tries. Try again in 15 minutes.");
  });

  it("takes no more digits once the profile is locked", async () => {
    const { calls } = await enter(() =>
      json({ code: "pin_locked", message: "too many wrong PINs; try again later" }, 403),
    );
    await screen.findByText("Too many tries. Try again in 15 minutes.");
    fireEvent.change(screen.getByLabelText("PIN"), { target: { value: "5678" } });
    await new Promise((r) => setTimeout(r, 20));
    expect(calls.filter((c) => c.path.endsWith("/unlock"))).toHaveLength(1);
    expect(screen.getByText("Too many tries. Try again in 15 minutes.")).toBeTruthy();
    expect(screen.getByLabelText("PIN")).toHaveProperty("value", "");
  });

  it("says what went wrong in the error's own words", async () => {
    await enter(() => json({ code: "internal", message: "The server broke." }, 500));
    await screen.findByText("The server broke.");
  });

  it("forgets the error and the digits when the prompt is cancelled", async () => {
    await enter(() => json({ code: "forbidden", message: "wrong PIN" }, 403));
    await screen.findByText("Wrong PIN.");
    fireEvent.change(screen.getByLabelText("PIN"), { target: { value: "99" } });
    fireEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(screen.queryByText("Wrong PIN.")).toBeNull();
    fireEvent.click(screen.getByTestId("profile-Lee"));
    expect(screen.getByLabelText("PIN")).toHaveProperty("value", "");
  });
});

describe("a notice", () => {
  it("shows the model's notice over any screen until dismissed", async () => {
    const { model } = app();
    await screen.findByRole("textbox", { name: "Server" });
    act(() => model.fail("play.title", new Error("offline"), "Couldn’t play it."));
    expect(screen.getByRole("alert").textContent).toContain("Couldn’t play it.");
    fireEvent.click(screen.getByRole("button", { name: "OK" }));
    expect(screen.queryByRole("alert")).toBeNull();
    expect(model.notice).toBeUndefined();
  });

  it("takes focus, gives it back on Escape, and keeps that Escape from the screen under it", async () => {
    const { model } = app();
    const field = await screen.findByRole("textbox", { name: "Server" });
    field.focus();
    // Added after the app's own, as a page's or the player's is.
    const seen: string[] = [];
    const under = (e: KeyboardEvent) => seen.push(e.key);
    window.addEventListener("keydown", under, true);
    try {
      act(() => model.fail("play.title", new Error("offline"), "Couldn’t play it."));
      expect(document.activeElement).toBe(screen.getByRole("button", { name: "OK" }));
      fireEvent.keyDown(window, { key: "Escape" });
      expect(screen.queryByRole("alert")).toBeNull();
      expect(model.notice).toBeUndefined();
      expect(document.activeElement).toBe(field);
      expect(seen).toEqual([]);
      fireEvent.keyDown(window, { key: "Escape" });
      expect(seen).toEqual(["Escape"]);
    } finally {
      window.removeEventListener("keydown", under, true);
    }
  });
});

describe("a notice during full screen", () => {
  let full: Element | null = null;
  const enter = (el: Element | null) => {
    full = el;
    act(() => void document.dispatchEvent(new Event("fullscreenchange")));
  };
  beforeEach(() => {
    full = null;
    Object.defineProperty(document, "fullscreenElement", { configurable: true, get: () => full });
  });
  afterEach(() => void delete (document as { fullscreenElement?: unknown }).fullscreenElement);

  it("shows in the full-screen element, and in the page once that ends, focus kept", async () => {
    const { model } = app();
    await screen.findByRole("textbox", { name: "Server" });
    const player = document.body.appendChild(document.createElement("div"));
    enter(player);
    act(() => model.fail("subtitles", new Error("offline"), "Couldn’t change subtitles."));
    const alert = screen.getByRole("alert");
    expect(player.contains(alert)).toBe(true);
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "OK" }));

    enter(null);
    expect(player.contains(screen.getByRole("alert"))).toBe(false);
    expect(document.body.contains(screen.getByRole("alert"))).toBe(true);
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "OK" }));
    fireEvent.keyDown(window, { key: "Escape" });
    expect(screen.queryByRole("alert")).toBeNull();
    player.remove();
  });
});

describe("an error on a sign-in screen", () => {
  const found = { base: "http://s", encrypted: true, health: { version: "0.61.1", status: "ok" } };

  it("is announced when the server check finds no server", async () => {
    app();
    const server = await screen.findByRole("textbox", { name: "Server" });
    expect(screen.getAllByRole("alert", { hidden: true })).toHaveLength(2);
    expect(screen.queryByRole("alert")).toBeNull();
    fireEvent.change(server, { target: { value: "nowhere.lan" } });
    fireEvent.blur(server);
    expect((await screen.findByRole("alert")).textContent).toBe(
      "No Rabbit Ears server answered at nowhere.lan.",
    );
  });

  it("is announced when the password is wrong", async () => {
    const { model } = app({
      "GET /health": { status: "ok", version: "0.61.1" },
      "POST /auth/sign-in": () => json({ code: "unauthorized", message: "no" }, 401),
    });
    const server = await screen.findByRole("textbox", { name: "Server" });
    fireEvent.change(server, { target: { value: "media.lan" } });
    fireEvent.blur(server);
    await waitFor(() => expect(model.phase.kind).toBe("sign-in"));
    expect(screen.getAllByRole("alert", { hidden: true })).toHaveLength(2);
    expect(screen.queryByRole("alert")).toBeNull();
    fireEvent.change(screen.getByLabelText("Email"), { target: { value: "avery@example.com" } });
    fireEvent.change(screen.getByLabelText("Password"), { target: { value: "secret" } });
    fireEvent.submit(screen.getByRole("button", { name: "Sign in" }));
    expect((await screen.findByRole("alert")).textContent).toBe("Email or password is wrong.");
  });

  it("is announced when the household choice is refused", async () => {
    const { model } = app({
      "PUT /me/household": () => json({ code: "internal", message: "The server broke." }, 500),
    });
    await act(() =>
      model.signedIn(
        found as never,
        {
          token: "t",
          me: { profiles: [] },
          households: [
            { id: "h1", name: "The Den" },
            { id: "h2", name: "Away" },
          ],
        } as never,
      ),
    );
    expect(screen.getByRole("alert", { hidden: true }).textContent).toBe("");
    screen.getByRole("button", { name: "The Den · Yours" });
    fireEvent.click(screen.getByRole("button", { name: "Away · Visiting" }));
    expect((await screen.findByRole("alert")).textContent).toBe("The server broke.");
  });

  it("is announced when a PIN is wrong, and the hint is not", async () => {
    const kit = { id: "0190a000-0000-7000-8000-00000000000b", name: "Kit", hasPin: true };
    const { model } = app({
      [`POST /profiles/${kit.id}/unlock`]: () =>
        json({ code: "forbidden", message: "wrong PIN" }, 403),
    });
    await act(() =>
      model.signedIn(found as never, { token: "t", me: { profiles: [kit] } } as never),
    );
    fireEvent.click(screen.getByTestId("profile-Kit"));
    expect(screen.queryByRole("alert")).toBeNull();
    screen.getByText("Forgot it? An adult in your household can reset it.");
    fireEvent.change(screen.getByLabelText("PIN"), { target: { value: "1234" } });
    expect((await screen.findByRole("alert")).textContent).toBe("Wrong PIN.");
    expect(screen.queryByText(/Forgot it/)).toBeNull();
  });

  it("is announced when a profile without a PIN is refused", async () => {
    const kit = { id: "0190a000-0000-7000-8000-00000000000b", name: "Kit", hasPin: false };
    const { model } = app({
      [`POST /profiles/${kit.id}/unlock`]: () =>
        json({ code: "internal", message: "The server broke." }, 500),
    });
    await act(() =>
      model.signedIn(found as never, { token: "t", me: { profiles: [kit] } } as never),
    );
    fireEvent.click(screen.getByTestId("profile-Kit"));
    expect((await screen.findByRole("alert")).textContent).toBe("The server broke.");
  });

  it("says the server is being checked as a status", async () => {
    let answer!: () => void;
    const answered = new Promise<void>((r) => (answer = r));
    app({ "GET /health": { status: "ok", version: "0.61.1" } }, (req) =>
      req.url.includes("//media.lan") ? answered : Promise.resolve(),
    );
    const server = await screen.findByRole("textbox", { name: "Server" });
    fireEvent.change(server, { target: { value: "media.lan" } });
    fireEvent.blur(server);
    expect((await screen.findByRole("status")).textContent).toBe("Checking media.lan…");
    await act(async () => answer());
  });
});
