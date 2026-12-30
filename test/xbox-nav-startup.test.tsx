import { act } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import type { WebView } from "../src/shared/platform/host";
// Loaded with the file, so the test's own time is main's run and not the app's transform.
import "../src/xbox/app";

describe("the Xbox app starting", () => {
  const global = globalThis as { chrome?: { webview?: WebView } };
  afterEach(() => delete global.chrome);

  it("lets the TV dim again, as after the shell reloads a page that was playing", async () => {
    const sent: unknown[] = [];
    global.chrome = { webview: { addEventListener: () => {}, postMessage: (m) => sent.push(m) } };
    document.body.innerHTML = '<div id="root"></div>';
    // act runs the launch's renders and effects before the test ends, not after jsdom has closed.
    await act(() => import("../src/xbox/main"));
    expect(sent).toContainEqual({ type: "awake", on: false });
  });
});
