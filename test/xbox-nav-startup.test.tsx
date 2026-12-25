import { afterEach, describe, expect, it } from "vitest";
import type { WebView } from "../src/shared/platform/host";

describe("the Xbox app starting", () => {
  const global = globalThis as { chrome?: { webview?: WebView } };
  afterEach(() => delete global.chrome);

  it("lets the TV dim again, as after the shell reloads a page that was playing", async () => {
    const sent: unknown[] = [];
    global.chrome = { webview: { addEventListener: () => {}, postMessage: (m) => sent.push(m) } };
    document.body.innerHTML = '<div id="root"></div>';
    await import("../src/xbox/main");
    expect(sent).toContainEqual({ type: "awake", on: false });
  });
});
