import { Reporter } from "@rabbit-ears/core/report";
import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { AppModel } from "../src/shared/app/model";
import type { WebView } from "../src/shared/platform/host";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { NavProvider, useCommand, useCommands } from "../src/xbox/nav";
import { ServerScreen } from "../src/xbox/screens/server";

const global = globalThis as { chrome?: { webview?: WebView } };
let sent: unknown[] = [];
let shell: ((e: { data: unknown }) => void)[] = [];
/** Whether the shell lets the system take B, as it last heard; the shell keeps it across pages. */
let root: boolean | undefined;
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
    webview: {
      addEventListener: (_, l) => shell.push(l),
      postMessage: (m) => {
        sent.push(m);
        const r = m as { type?: string; on?: boolean };
        if (r.type === "root") root = r.on;
      },
    },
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
    expect(root).toBe(true);
    const input = screen.getByLabelText("Server address");
    act(() => input.focus());
    expect(root).toBe(false);
    fireEvent.keyDown(input, { key: "GamepadB" });
    // The press's second arrival must still reach the page, not the system.
    expect(root).toBe(false);
    shellBack();
    expect(document.activeElement).not.toBe(input);

    // A later press is Back again: on the first screen it is the system's.
    await waitFor(() => expect(root).toBe(true));
  });
});

/** A screen with something of its own to close, as a pushed screen over the first. */
function Closable() {
  const [open, setOpen] = useState(true);
  useCommand(
    "back",
    () => setOpen(false),
    () => open,
  );
  return open ? <div>Open</div> : null;
}

describe("B that closes the last thing open", () => {
  it("keeps the rest of the press for the page, then gives B to the system", async () => {
    render(
      <>
        <Commands />
        <Closable />
      </>,
    );
    expect(root).toBe(false);
    fireEvent.keyDown(window, { key: "GamepadB" });
    expect(screen.queryByText("Open")).toBeNull();
    expect(root).toBe(false);
    shellBack();
    await waitFor(() => expect(root).toBe(true));
  });
});
