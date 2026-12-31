// DOM focus follows the D-pad's, so Narrator reads the control focused, and moves nothing on screen.
import { Reporter } from "@rabbit-ears/core/report";
import { act, fireEvent, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AppModel } from "../src/shared/app/model";
import type { Found } from "../src/shared/app/server";
import { HouseholdScreen } from "../src/xbox/screens/household";
import { ServerScreen } from "../src/xbox/screens/server";
import { SignInScreen } from "../src/xbox/screens/sign-in";
import { WhoScreen } from "../src/xbox/screens/who";
import { fakeServer, json, renderScreen, type Answer } from "./support";

const FOUND = {
  base: "http://s",
  encrypted: true,
  health: { version: "0.61.1", status: "ok", serverName: "Den" },
} as unknown as Found;

const AVERY = { id: "0190a000-0000-7000-8000-00000000000a", name: "Avery", hasPin: true };
const BLAKE = { id: "0190a000-0000-7000-8000-00000000000b", name: "Blake", hasPin: false };

const KEY = { enter: 13, left: 37, right: 39 };

/** A controller press, past the navigation's key throttle, and the moves it settles into. */
async function press(keyCode: number) {
  await new Promise((r) => setTimeout(r, 100));
  fireEvent.keyDown(window, { keyCode });
  fireEvent.keyUp(window, { keyCode });
  await act(() => new Promise((r) => setTimeout(r, 30)));
}

function app(routes: Record<string, Answer> = {}) {
  const server = fakeServer({
    "POST /device-links": {
      id: "l1",
      code: "7KQ4-MNP2",
      link: "/link?code=7KQ4-MNP2",
      expiresAt: new Date(Date.now() + 600_000).toISOString(),
      pollToken: "t1",
    },
    ...routes,
  });
  return new AppModel({
    storage: { get: () => undefined, set: () => {} },
    reporter: new Reporter(),
    fetch: server.fetch,
    deviceModel: "Xbox",
    client: "xbox",
  });
}

async function who(profiles = [AVERY, BLAKE], routes: Record<string, Answer> = {}) {
  const model = app(routes);
  await model.signedIn(FOUND, {
    token: "t",
    me: { profiles, account: { name: "Avery" } },
  } as never);
  renderScreen(model, <WhoScreen />);
}

// A Back the page took arms a 300 ms timer in the navigation that reads the DOM; let it fire before the DOM goes.
afterEach(async () => {
  vi.restoreAllMocks();
  await new Promise((r) => setTimeout(r, 300));
});

describe("DOM focus", () => {
  it("follows the D-pad between controls", async () => {
    await who();
    const avery = screen.getByTestId("profile-Avery");
    await waitFor(() => expect(document.activeElement).toBe(avery));
    await press(KEY.right);
    expect(document.activeElement).toBe(screen.getByTestId("profile-Blake"));
    await press(KEY.left);
    expect(document.activeElement).toBe(avery);
  });

  it("lands on the control a screen focuses first", async () => {
    await who();
    fireEvent.click(screen.getByTestId("profile-Avery"));
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole("button", { name: "1" })),
    );
  });

  it("scrolls nothing into view itself, leaving that to the app", async () => {
    const focus = vi.spyOn(HTMLElement.prototype, "focus");
    await who();
    await press(KEY.right);
    await press(KEY.left);
    expect(focus).toHaveBeenCalled();
    for (const [options] of focus.mock.calls) expect(options).toEqual({ preventScroll: true });
  });

  it("names the field the D-pad holds, as its label", async () => {
    renderScreen(app(), <ServerScreen />);
    const field = await screen.findByRole("group", { name: "Server address" });
    await waitFor(() => expect(document.activeElement).toBe(field));
  });

  it("goes into a text field only when A opens it, and back to the field when it closes", async () => {
    renderScreen(app(), <ServerScreen />);
    const input = screen.getByRole("textbox", { name: "Server address" });
    const field = input.parentElement!;
    await waitFor(() => expect(document.activeElement).toBe(field));
    await press(KEY.enter);
    expect(document.activeElement).toBe(input);
    fireEvent.change(input, { target: { value: "den" } });
    fireEvent.keyDown(input, { key: "Escape" });
    expect(document.activeElement).toBe(field);
    await press(KEY.enter);
    expect(document.activeElement).toBe(input);
    expect(input).toHaveProperty("value", "den");
  });
});

describe("Who's watching", () => {
  it("returns focus to the profile whose PIN was asked when the pad closes", async () => {
    await who([
      { ...AVERY, hasPin: false },
      { ...BLAKE, hasPin: true },
    ]);
    await waitFor(() => expect(document.activeElement).toBe(screen.getByTestId("profile-Avery")));
    fireEvent.click(screen.getByTestId("profile-Blake"));
    await screen.findByRole("heading", { name: "Enter Blake’s PIN" });
    fireEvent.click(screen.getByRole("button", { name: "Back" }));
    await waitFor(() => expect(document.activeElement).toBe(screen.getByTestId("profile-Blake")));
  });
});

describe("a live region", () => {
  it("announces the PIN's progress", async () => {
    await who();
    fireEvent.click(screen.getByTestId("profile-Avery"));
    fireEvent.click(screen.getByRole("button", { name: "1" }));
    expect(screen.getByRole("status", { name: "1 of 4 digits entered" })).toBeTruthy();
  });

  it("announces the link code", async () => {
    renderScreen(app(), <SignInScreen found={FOUND} />);
    expect(await screen.findByRole("status", { name: "Code 7KQ4MNP2" })).toBeTruthy();
  });

  it("announces a server check that finds no server", async () => {
    renderScreen(app(), <ServerScreen />);
    const input = screen.getByRole("textbox", { name: "Server address" });
    expect(screen.queryByRole("alert")).toBeNull();
    fireEvent.change(input, { target: { value: "nowhere.lan" } });
    fireEvent.keyDown(input, { key: "Enter" });
    expect((await screen.findByRole("alert")).textContent).toBe(
      "No Rabbit Ears server answered at nowhere.lan.",
    );
  });

  it("announces a refused password", async () => {
    renderScreen(
      app({ "POST /auth/sign-in": () => json({ code: "unauthorized", message: "no" }, 401) }),
      <SignInScreen found={FOUND} />,
    );
    fireEvent.click(screen.getByRole("button", { name: "Sign in with a password instead" }));
    fireEvent.change(screen.getByRole("textbox", { name: "Email" }), {
      target: { value: "avery@example.com" },
    });
    const secret = screen.getByPlaceholderText("Password");
    fireEvent.change(secret, { target: { value: "secret" } });
    expect(screen.queryByRole("alert")).toBeNull();
    fireEvent.keyDown(secret, { key: "Enter" });
    expect((await screen.findByRole("alert")).textContent).toBe("Email or password is wrong.");
  });

  it("announces a refused household", async () => {
    const households = [
      { id: "h1", name: "The Den" },
      { id: "h2", name: "Away" },
    ];
    const model = app({
      "PUT /me/household": () => json({ code: "internal", message: "The server broke." }, 500),
    });
    await model.signedIn(FOUND, { token: "t", me: { profiles: [] }, households } as never);
    renderScreen(model, <HouseholdScreen households={households} />);
    expect(screen.queryByRole("alert")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Away · Visiting" }));
    expect((await screen.findByRole("alert")).textContent).toBe("The server broke.");
  });

  it("announces a wrong PIN, and not the hint it replaces", async () => {
    await who([AVERY], {
      [`POST /profiles/${AVERY.id}/unlock`]: () => json({ code: "forbidden", message: "no" }, 403),
    });
    fireEvent.click(screen.getByTestId("profile-Avery"));
    expect(screen.queryByRole("alert")).toBeNull();
    screen.getByText("Forgot it? An adult in your household can reset it.");
    for (const k of ["1", "2", "3", "4"]) fireEvent.click(screen.getByRole("button", { name: k }));
    expect((await screen.findByRole("alert")).textContent).toBe("Wrong PIN.");
    expect(screen.queryByText(/Forgot it/)).toBeNull();
  });

  it("announces a profile without a PIN that cannot be chosen", async () => {
    await who([BLAKE], {
      [`POST /profiles/${BLAKE.id}/unlock`]: () => json({ code: "internal", message: "no" }, 500),
    });
    expect(screen.queryByRole("alert")).toBeNull();
    fireEvent.click(screen.getByTestId("profile-Blake"));
    expect((await screen.findByRole("alert")).textContent).toBeTruthy();
  });
});
