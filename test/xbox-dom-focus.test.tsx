// DOM focus follows the D-pad's, so Narrator reads the control focused, and moves nothing on screen.
import { Reporter } from "@rabbit-ears/core/report";
import { act, fireEvent, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { AppModel } from "../src/shared/app/model";
import type { Found } from "../src/shared/app/server";
import { ServerScreen } from "../src/xbox/screens/server";
import { SignInScreen } from "../src/xbox/screens/sign-in";
import { WhoScreen } from "../src/xbox/screens/who";
import { fakeServer, renderScreen } from "./support";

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

function app() {
  const server = fakeServer({
    "POST /device-links": {
      id: "l1",
      code: "7KQ4-MNP2",
      link: "/link?code=7KQ4-MNP2",
      expiresAt: new Date(Date.now() + 600_000).toISOString(),
      pollToken: "t1",
    },
  });
  return new AppModel({
    storage: { get: () => undefined, set: () => {} },
    reporter: new Reporter(),
    fetch: server.fetch,
    deviceModel: "Xbox",
    client: "xbox",
  });
}

async function who(profiles = [AVERY, BLAKE]) {
  const model = app();
  await model.signedIn(FOUND, {
    token: "t",
    me: { profiles, account: { name: "Avery" } },
  } as never);
  renderScreen(model, <WhoScreen />);
}

afterEach(() => {
  vi.restoreAllMocks();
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
});
