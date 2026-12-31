// After a sign-out the Server field starts at the server last signed in to, on
// both apps, as the Apple apps' does.
import { Reporter } from "@rabbit-ears/core/report";
import { act, fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { App } from "../src/desktop/app";
import { AppModel, type ClientName } from "../src/shared/app/model";
import { ModelProvider } from "../src/shared/ui/model-context";
import { ServerScreen, UnencryptedScreen } from "../src/xbox/screens/server";
import { fakeServer, renderScreen } from "./support";

const found = {
  base: "http://media.lan:8477",
  encrypted: false,
  health: { version: "0.61.1", status: "ok" },
} as never;
const profile = { id: "0190a000-0000-7000-8000-00000000000a", name: "Avery", hasPin: false };

/** A model signed in to found and signed out again. */
async function signedOut(client: ClientName) {
  const kept = new Map<string, string>();
  const model = new AppModel({
    storage: { get: (k) => kept.get(k), set: (k, v) => (v ? kept.set(k, v) : kept.delete(k)) },
    reporter: new Reporter(),
    fetch: fakeServer({ "POST /auth/sign-out": null, "POST /me/lock": null }).fetch,
    deviceModel: "Test",
    client,
  });
  await model.signedIn(found, {
    token: "t",
    me: { activeProfileId: profile.id, profiles: [profile] },
  } as never);
  model.signOut();
  return model;
}

describe("the Server field after a sign-out", () => {
  it("starts at the last server on the Xbox", async () => {
    renderScreen(await signedOut("xbox"), <ServerScreen />);
    expect(screen.getByRole("textbox", { name: "Server address" })).toHaveProperty(
      "value",
      "media.lan:8477",
    );
    expect(
      screen.getByRole("button", { name: "Check address" }).getAttribute("aria-disabled"),
    ).not.toBe("true");
  });

  it("starts at the last server on the desktop", async () => {
    render(
      <ModelProvider model={await signedOut("windows")}>
        <App />
      </ModelProvider>,
    );
    expect(await screen.findByRole("textbox", { name: "Server" })).toHaveProperty(
      "value",
      "media.lan:8477",
    );
  });

  it("starts blank before a first sign-in", async () => {
    const model = new AppModel({
      storage: { get: () => undefined, set: () => {} },
      reporter: new Reporter(),
      deviceModel: "Test",
      client: "xbox",
    });
    renderScreen(model, <ServerScreen />);
    expect(screen.getByRole("textbox", { name: "Server address" })).toHaveProperty("value", "");
  });
});

describe("the Server field after declining plain http", () => {
  const plain = {
    base: "http://192.168.1.20:8080",
    encrypted: false,
    health: { version: "0.61.1", status: "ok" },
  } as never;
  const model = (client: ClientName) =>
    new AppModel({
      storage: { get: () => undefined, set: () => {} },
      reporter: new Reporter(),
      deviceModel: "Test",
      client,
    });

  it("keeps the address on the desktop", async () => {
    const m = model("windows");
    render(
      <ModelProvider model={m}>
        <App />
      </ModelProvider>,
    );
    act(() => m.chose(plain));
    fireEvent.click(await screen.findByRole("button", { name: "Cancel" }));
    expect(await screen.findByRole("textbox", { name: "Server" })).toHaveProperty(
      "value",
      "192.168.1.20:8080",
    );
  });

  it("keeps the address on the Xbox", async () => {
    const m = model("xbox");
    m.chose(plain);
    renderScreen(m, <UnencryptedScreen />);
    fireEvent.click(screen.getByRole("button", { name: "Choose another server" }));
    expect(m.phase.kind).toBe("server");
    renderScreen(m, <ServerScreen />);
    expect(screen.getByRole("textbox", { name: "Server address" })).toHaveProperty(
      "value",
      "192.168.1.20:8080",
    );
  });
});
