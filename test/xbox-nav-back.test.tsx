import { Reporter } from "@rabbit-ears/core/report";
import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { AppModel } from "../src/shared/app/model";
import type { WebView } from "../src/shared/platform/host";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { NavProvider, useCommands } from "../src/xbox/nav";
import { ServerScreen } from "../src/xbox/screens/server";

const global = globalThis as { chrome?: { webview?: WebView } };
let sent: unknown[] = [];
let shell: ((e: { data: unknown }) => void)[] = [];
const exits = () => sent.filter((m) => (m as { type?: string }).type === "exit").length;
/** The system's Back request, which the shell passes on as well as the key. */
const shellBack = () => act(() => shell.forEach((l) => l({ data: { type: "back" } })));

function Commands() {
  useCommands();
  return null;
}

beforeEach(() => {
  sent = [];
  shell = [];
  global.chrome = {
    webview: { addEventListener: (_, l) => shell.push(l), postMessage: (m) => sent.push(m) },
  };
});

afterEach(() => {
  cleanup();
  delete global.chrome;
});

describe("B in a text field", () => {
  it("only closes the field, though the shell passes the same press on", async () => {
    startFocus();
    const model = new AppModel({
      storage: { get: () => undefined, set: () => {} },
      reporter: new Reporter(),
      fetch: async () => new Response(null, { status: 404 }),
      deviceModel: "Xbox",
      client: "xbox",
    });
    render(
      <ModelProvider model={model}>
        <NavProvider nav={{ push: () => {}, pop: () => {}, tab: () => {} }}>
          <Commands />
          <ServerScreen />
        </NavProvider>
      </ModelProvider>,
    );
    const input = screen.getByLabelText("Server address");
    act(() => input.focus());
    fireEvent.keyDown(input, { key: "GamepadB" });
    shellBack();
    expect(document.activeElement).not.toBe(input);
    expect(exits()).toBe(0);

    // A later press is Back again: on the first screen it leaves.
    await new Promise((r) => setTimeout(r, 350));
    fireEvent.keyDown(window, { key: "GamepadB" });
    shellBack();
    expect(exits()).toBe(1);
  });
});
