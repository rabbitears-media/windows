import { Reporter } from "@rabbit-ears/core/report";
import type { ReactElement } from "react";
import { act, fireEvent, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { AppModel } from "../src/shared/app/model";
import type { Found } from "../src/shared/app/server";
import type { WebView } from "../src/shared/platform/host";
import { App } from "../src/xbox/app";
import { dispatch, useCommands } from "../src/xbox/nav";
import { HouseholdScreen } from "../src/xbox/screens/household";
import { ServerScreen, UnencryptedScreen } from "../src/xbox/screens/server";
import { SignInScreen } from "../src/xbox/screens/sign-in";
import { WhoScreen } from "../src/xbox/screens/who";
import { fakeServer, json, renderScreen, type Answer } from "./support";

const FOUND = {
  base: "http://s",
  encrypted: true,
  health: { version: "0.61.1", status: "ok", serverName: "Den" },
} as unknown as Found;

const AVERY = { id: "0190a000-0000-7000-8000-00000000000a", name: "Avery", hasPin: true };
const HOUSEHOLDS = [
  { id: "0190a000-0000-7000-8000-0000000000b1", name: "Avery" },
  { id: "0190a000-0000-7000-8000-0000000000b2", name: "Blake" },
];

function app(
  routes: Record<string, Answer> = {},
  held: Promise<void> = Promise.resolve(),
  kept = new Map<string, string>(),
) {
  const server = fakeServer({
    "POST /device-links": {
      id: "l1",
      code: "7KQ4-MNP2",
      link: "/link?code=7KQ4-MNP2",
      expiresAt: "2026-12-25T00:10:00Z",
      pollToken: "t1",
    },
    "POST /auth/sign-out": null,
    ...routes,
  });
  const model = new AppModel({
    storage: { get: (k) => kept.get(k), set: (k, v) => (v ? kept.set(k, v) : kept.delete(k)) },
    reporter: new Reporter(),
    fetch: (req) => held.then(() => server.fetch(req)),
    deviceModel: "Xbox",
    client: "xbox",
  });
  return { model, ...server };
}

/** Signs the device in with the PIN-locked Avery, and the households given, as a password sign-in does. */
async function signedIn(routes: Record<string, Answer> = {}, households: unknown[] = []) {
  const world = app(routes);
  await world.model.signedIn(FOUND, {
    token: "t",
    me: { profiles: [AVERY], account: { name: "Avery" } },
    households,
  } as never);
  return world;
}

/** The app's command listener, over screen. */
function Commands({ screen }: { screen: ReactElement }) {
  useCommands();
  return screen;
}

const global = globalThis as { chrome?: { webview?: WebView } };
let sent: unknown[] = [];
/** Whether the shell lets the system take B, as it last heard; the shell keeps it across pages. */
let root: boolean | undefined;
const exited = () => sent.some((m) => (m as { type?: string }).type === "exit");
const back = () => act(() => void dispatch("back"));

beforeEach(() => {
  sent = [];
  global.chrome = {
    webview: {
      addEventListener: () => {},
      postMessage: (m) => {
        sent.push(m);
        const r = m as { type?: string; on?: boolean };
        if (r.type === "root") root = r.on;
      },
    },
  };
});

afterEach(() => {
  delete global.chrome;
});

describe("launching with a kept sign-in", () => {
  it("says Loading… until the server answers, and no longer", async () => {
    let answer!: () => void;
    const answered = new Promise<void>((r) => (answer = r));
    const { model } = app(
      { "GET /me": { profiles: [AVERY], account: { name: "Avery" } } },
      answered,
      new Map([
        ["server", "http://s"],
        ["token", "t"],
      ]),
    );
    renderScreen(model, <App />);
    expect(model.phase.kind).toBe("starting");
    expect(screen.getByText("Loading…").closest(".page")).toBeTruthy();
    await act(async () => answer());
    await waitFor(() => expect(model.phase.kind).not.toBe("starting"));
    expect(screen.queryByText("Loading…")).toBeNull();
  });
});

describe("Back on the first screen of a flow", () => {
  it("is the system's on the server screen, which suspends the app", () => {
    const { model } = app();
    renderScreen(model, <Commands screen={<ServerScreen />} />);
    expect(root).toBe(true);
    back();
    expect(exited()).toBe(false);
  });

  it("is the system's on Who's watching, until the PIN pad opens", async () => {
    const { model } = await signedIn();
    renderScreen(model, <WhoScreen />);
    expect(root).toBe(true);
    back();
    expect(exited()).toBe(false);
    fireEvent.click(screen.getByTestId("profile-Avery"));
    expect(root).toBe(false);
  });
});

describe("Back on a later onboarding screen goes one step back", () => {
  it("closes the PIN pad", async () => {
    const { model } = await signedIn();
    renderScreen(model, <WhoScreen />);
    fireEvent.click(screen.getByTestId("profile-Avery"));
    screen.getByText("Enter Avery’s PIN");
    expect(root).toBe(false);
    back();
    expect(exited()).toBe(false);
    expect(screen.queryByText("Enter Avery’s PIN")).toBeNull();
    screen.getByText("Who’s watching?");
  });

  it("returns from the password to the code", () => {
    const { model } = app();
    renderScreen(model, <SignInScreen found={FOUND} />);
    fireEvent.click(screen.getByRole("button", { name: "Sign in with a password instead" }));
    screen.getByText("Sign in to Den");
    expect(root).toBe(false);
    back();
    expect(exited()).toBe(false);
    screen.getByText("Link this Xbox");
  });

  it("goes from the code to choosing another server", async () => {
    const { model } = app();
    renderScreen(model, <SignInScreen found={FOUND} />);
    expect(root).toBe(false);
    back();
    expect(exited()).toBe(false);
    await waitFor(() => expect(model.phase.kind).toBe("server"));
  });

  it("goes from an unencrypted server to choosing another", async () => {
    const { model } = app();
    model.chose({ ...FOUND, encrypted: false });
    renderScreen(model, <UnencryptedScreen />);
    expect(root).toBe(false);
    back();
    expect(exited()).toBe(false);
    await waitFor(() => expect(model.phase.kind).toBe("server"));
  });

  it("marks the adult's own household and the ones visited", async () => {
    const { model } = await signedIn({}, HOUSEHOLDS);
    renderScreen(model, <HouseholdScreen households={HOUSEHOLDS} />);
    screen.getByRole("button", { name: "Avery · Yours" });
    screen.getByRole("button", { name: "Blake · Visiting" });
  });

  it("signs out from choosing a household", async () => {
    const { model, to } = await signedIn({}, HOUSEHOLDS);
    expect(model.phase.kind).toBe("household");
    renderScreen(model, <HouseholdScreen households={HOUSEHOLDS} />);
    expect(root).toBe(false);
    back();
    expect(exited()).toBe(false);
    await waitFor(() => expect(model.phase.kind).toBe("server"));
    expect(to("/auth/sign-out")).toHaveLength(1);
  });
});

describe("a wrong PIN", () => {
  async function enter(answer: Answer) {
    const world = await signedIn({ [`POST /profiles/${AVERY.id}/unlock`]: answer });
    renderScreen(world.model, <WhoScreen />);
    fireEvent.click(screen.getByTestId("profile-Avery"));
    for (const k of ["1", "2", "3", "4"]) fireEvent.click(screen.getByRole("button", { name: k }));
    return world;
  }

  it("says so", async () => {
    await enter(() => json({ code: "forbidden", message: "wrong PIN" }, 403));
    await screen.findByText("Wrong PIN.");
  });

  it("says the profile is locked after too many", async () => {
    await enter(() =>
      json({ code: "pin_locked", message: "too many wrong PINs; try again later" }, 403),
    );
    await screen.findByText("Too many tries. Try again in 15 minutes.");
  });

  it("takes no more digits once the profile is locked", async () => {
    const { to } = await enter(() =>
      json({ code: "pin_locked", message: "too many wrong PINs; try again later" }, 403),
    );
    await screen.findByText("Too many tries. Try again in 15 minutes.");
    expect(screen.getByRole("button", { name: "1" }).getAttribute("aria-disabled")).toBe("true");
    for (const k of ["1", "2", "3", "4"]) fireEvent.click(screen.getByRole("button", { name: k }));
    await new Promise((r) => setTimeout(r, 50));
    expect(to(`/profiles/${AVERY.id}/unlock`)).toHaveLength(1);
    expect(screen.getByRole("status").getAttribute("aria-label")).toBe("0 of 4 digits entered");
  });

  it("is forgotten when the PIN pad closes", async () => {
    await enter(() => json({ code: "forbidden", message: "wrong PIN" }, 403));
    await screen.findByText("Wrong PIN.");
    back();
    screen.getByText("Who’s watching?");
    expect(screen.queryByText("Wrong PIN.")).toBeNull();
  });
});

describe("Who's watching", () => {
  it("marks the profiles that ask for a PIN, as tvOS does", async () => {
    const blake = { id: "0190a000-0000-7000-8000-00000000000b", name: "Blake", hasPin: false };
    const { model } = app();
    await model.signedIn(FOUND, {
      token: "t",
      me: { profiles: [AVERY, blake], account: { name: "Avery" } },
      households: [],
    } as never);
    renderScreen(model, <WhoScreen />);
    const avery = screen.getByRole("button", { name: "Avery, PIN required" });
    const plain = screen.getByRole("button", { name: "Watch as Blake" });
    expect(avery.querySelector(".lock-badge")).not.toBeNull();
    expect(plain.querySelector(".lock-badge")).toBeNull();
  });

  it("names the server once launch's Health answers, which launch does not wait on", async () => {
    let answer = () => {};
    const health = new Promise<void>((r) => (answer = r));
    const server = fakeServer({
      "GET /me": { profiles: [AVERY], account: { name: "Avery" } },
      "GET /health": FOUND.health,
    });
    const kept = new Map([
      ["server", "http://s"],
      ["token", "t"],
    ]);
    const model = new AppModel({
      storage: { get: (k) => kept.get(k), set: (k, v) => (v ? kept.set(k, v) : kept.delete(k)) },
      reporter: new Reporter(),
      fetch: (req) =>
        (req.url.endsWith("/health") ? health : Promise.resolve()).then(() => server.fetch(req)),
      deviceModel: "Xbox",
      client: "xbox",
    });
    void model.start();
    await waitFor(() => expect(model.phase.kind).toBe("who"));
    renderScreen(model, <WhoScreen />);
    screen.getByText("Rabbit Ears");
    act(answer);
    await screen.findByText("Den");
    expect(server.to("/health")).toHaveLength(1);
  });
});
