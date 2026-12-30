import { Reporter } from "@rabbit-ears/core/report";
import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { App } from "../src/desktop/app";
import { AppModel } from "../src/shared/app/model";
import { ModelProvider } from "../src/shared/ui/model-context";
import { fakeServer, type Answer } from "./support";

/** The desktop app on the fake server routes make, each answer waiting for held. */
function app(routes: Record<string, Answer> = {}, held: Promise<void> = Promise.resolve()) {
  const server = fakeServer(routes);
  const kept = new Map<string, string>();
  const model = new AppModel({
    storage: { get: (k) => kept.get(k), set: (k, v) => (v ? kept.set(k, v) : kept.delete(k)) },
    reporter: new Reporter(),
    fetch: (req) => held.then(() => server.fetch(req)),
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

afterEach(cleanup);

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
