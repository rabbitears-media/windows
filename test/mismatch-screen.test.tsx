// The screen a launch shows when the server answered with what this build
// can't use, on the Xbox and the desktop: which side to update, Try again and
// Sign out.
import { Reporter } from "@rabbit-ears/core/report";
import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { MismatchView } from "../src/desktop/screens/sign-in";
import { API_VERSION } from "../src/shared/app/mismatch";
import { AppModel } from "../src/shared/app/model";
import { ModelProvider } from "../src/shared/ui/model-context";
import { MismatchScreen } from "../src/xbox/screens/server";
import { fakeServer, json, renderScreen, type Answer } from "./support";

const avery = { id: "0190a000-0000-7000-8000-00000000000a", name: "Avery", hasPin: false };
const me = { account: { name: "Avery" }, activeProfileId: avery.id, profiles: [avery] };

/** A launch signed in to a server whose Me answers first, then as me does, and whose Health gives version. */
async function launched(version: string, first: Answer = {}) {
  let answer: Answer = first;
  const server = fakeServer({
    "GET /me": () => answer,
    "GET /health": { status: "ok", version },
    "POST /auth/sign-out": null,
  });
  const kept = new Map([
    ["server", "http://media.lan"],
    ["token", "t"],
  ]);
  const model = new AppModel({
    storage: { get: (k) => kept.get(k), set: (k, v) => (v ? kept.set(k, v) : kept.delete(k)) },
    reporter: new Reporter(),
    fetch: server.fetch,
    deviceModel: "Xbox",
    client: "xbox",
  });
  await model.start();
  return { model, kept, usable: () => (answer = me) };
}

afterEach(cleanup);

describe("the Xbox mismatch screen", () => {
  it("says the server needs an update, and goes on once Try again finds a Me it can use", async () => {
    const { model, kept, usable } = await launched("0.51.0");
    renderScreen(model, <MismatchScreen />);
    screen.getByText("This server needs an update");
    screen.getByText("media.lan runs Rabbit Ears 0.51.0. This app needs 0.52.0 or later.");
    usable();
    await act(async () => fireEvent.click(screen.getByRole("button", { name: "Try again" })));
    await waitFor(() => expect(model.phase.kind).toBe("who"));
    expect(kept.get("token")).toBe("t");
  });

  it("says the app needs an update when the server refuses this build as too old", async () => {
    const tooOld = json({ code: "client_too_old", message: "Update the app." }, 426);
    const { model, kept } = await launched("0.99.0", tooOld);
    renderScreen(model, <MismatchScreen />);
    screen.getByText("This app needs an update");
    screen.getByText("media.lan no longer supports this version. Update Rabbit Ears to continue.");
    expect(kept.get("token")).toBe("t");
  });

  it("signs out on Sign out", async () => {
    const { model, kept } = await launched("0.99.0");
    renderScreen(model, <MismatchScreen />);
    screen.getByText("This app and the server don’t match");
    fireEvent.click(screen.getByRole("button", { name: "Sign out" }));
    await waitFor(() => expect(model.phase.kind).toBe("server"));
    expect(kept.has("token")).toBe(false);
  });
});

describe("the desktop mismatch card", () => {
  it("names both versions, and offers Try again and Sign out", async () => {
    const { model, kept } = await launched("0.99.0");
    if (model.phase.kind !== "mismatched") throw new Error(model.phase.kind);
    render(
      <ModelProvider model={model}>
        <MismatchView mismatch={model.phase.mismatch} />
      </ModelProvider>,
    );
    screen.getByText("This app and the server don’t match");
    screen.getByText(
      `media.lan runs Rabbit Ears 0.99.0; this app was built for ${API_VERSION}. Update whichever is older.`,
    );
    await act(async () => fireEvent.click(screen.getByRole("button", { name: "Try again" })));
    expect(model.phase.kind).toBe("mismatched");
    fireEvent.click(screen.getByRole("button", { name: "Sign out" }));
    await waitFor(() => expect(model.phase.kind).toBe("server"));
    expect(kept.has("token")).toBe(false);
  });
});
