import { getCurrentFocusKey, setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { WebView } from "../src/shared/platform/host";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { dispatch } from "../src/xbox/nav";
import { Shell } from "../src/xbox/shell";
import { browsing, page } from "./support";

const loading = vi.hoisted(() => ({ finish: () => {}, reload: () => {} }));

// Two tabs with two controls each, and pushed screens with one, at once or once loaded: what is
// reachable stays plain.
vi.mock("../src/xbox/routes", async () => {
  const { useEffect, useState } = await import("react");
  const { Button, FocusGroup } = await import("../src/xbox/focus");
  const { useNav } = await import("../src/xbox/nav");
  function Tab() {
    const nav = useNav();
    return (
      <FocusGroup>
        <Button title="Open" focusKey="open" autoFocus onPress={() => nav.push("detail")} />
        <Button title="Open slowly" focusKey="open-slowly" onPress={() => nav.push("slow")} />
      </FocusGroup>
    );
  }
  function Detail() {
    const nav = useNav();
    return (
      <FocusGroup>
        <Button title="Play" focusKey="play" autoFocus onPress={() => nav.pop()} />
      </FocusGroup>
    );
  }
  function Slow() {
    const [loaded, setLoaded] = useState(false);
    useEffect(() => {
      loading.finish = () => setLoaded(true);
      loading.reload = () => setLoaded(false);
    }, []);
    return loaded ? <Detail /> : <div>Loading…</div>;
  }
  return {
    TABS: [
      { key: "home", title: "Home", screen: Tab },
      { key: "search", title: "Search", screen: Tab },
    ],
    ROUTES: { detail: Detail, slow: Slow },
  };
});

const KEY = { enter: 13, left: 37, up: 38, right: 39, down: 40 };

/** A controller press, past the navigation's key throttle, and the moves it settles into. */
async function press(keyCode: number) {
  await new Promise((r) => setTimeout(r, 100));
  fireEvent.keyDown(window, { keyCode });
  fireEvent.keyUp(window, { keyCode });
  await act(() => new Promise((r) => setTimeout(r, 30)));
}

async function shell() {
  startFocus();
  const { model } = await browsing({ "GET /libraries": page([]) });
  render(
    <ModelProvider model={model}>
      <Shell />
    </ModelProvider>,
  );
  await waitFor(() => expect(getCurrentFocusKey()).toBe("open"));
  return model;
}

const global = globalThis as { chrome?: { webview?: WebView } };
/** Whether the shell lets the system take B, as it last heard. */
let root: boolean | undefined;

beforeEach(() => {
  global.chrome = {
    webview: {
      addEventListener: () => {},
      postMessage: (m) => {
        const r = m as { type?: string; on?: boolean };
        if (r.type === "root") root = r.on;
      },
    },
  };
});

afterEach(() => {
  delete global.chrome;
});

describe("a pushed screen", () => {
  it("keeps the D-pad in it, away from the tabs it hides", async () => {
    await shell();
    await press(KEY.enter);
    await waitFor(() => expect(getCurrentFocusKey()).toBe("play"));
    for (const key of [KEY.up, KEY.left, KEY.right, KEY.down]) {
      await press(key);
      expect(getCurrentFocusKey()).toBe("play");
    }
    expect(screen.getByRole("tab", { name: "Home", hidden: true }).ariaSelected).toBe("true");
  });

  it("takes the D-pad from the control that opened it while it loads", async () => {
    await shell();
    await act(() => setFocus("open-slowly"));
    await press(KEY.enter);
    screen.getByText("Loading…");
    const hidden = ["open", "open-slowly", "tab-home", "tab-search"];
    for (const key of [KEY.up, KEY.left, KEY.right, KEY.down]) {
      await press(key);
      expect(hidden).not.toContain(getCurrentFocusKey());
    }
    expect(screen.getByRole("tab", { name: "Home", hidden: true }).ariaSelected).toBe("true");
    act(() => loading.finish());
    await waitFor(() => expect(getCurrentFocusKey()).toBe("play"));
  });

  it("leaves DOM focus in no screen it hides", async () => {
    await shell();
    await act(() => setFocus("open-slowly"));
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "Open slowly" }));
    await press(KEY.enter);
    screen.getByText("Loading…");
    expect(document.activeElement).toBe(document.body);
    act(() => loading.finish());
    await waitFor(() =>
      expect(document.activeElement).toBe(screen.getByRole("button", { name: "Play" })),
    );
  });
});

describe("closing a pushed screen", () => {
  it("gives the focus back to the control that opened it", async () => {
    await shell();
    await press(KEY.enter);
    await waitFor(() => expect(getCurrentFocusKey()).toBe("play"));
    act(() => void dispatch("back"));
    await waitFor(() => expect(getCurrentFocusKey()).toBe("open"));
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "Open" }));
  });

  it("gives the focus back when closed by a control's press", async () => {
    await shell();
    await press(KEY.enter);
    await waitFor(() => expect(getCurrentFocusKey()).toBe("play"));
    await press(KEY.enter);
    await waitFor(() => expect(getCurrentFocusKey()).toBe("open"));
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "Open" }));
  });
});

describe("the notice", () => {
  it("gives focus back to where it was when dismissed", async () => {
    const model = await shell();
    act(() => model.tell("That didn’t play."));
    await waitFor(() => expect(getCurrentFocusKey()).not.toBe("open"));
    await press(KEY.enter);
    expect(screen.queryByRole("alert")).toBeNull();
    await waitFor(() => expect(getCurrentFocusKey()).toBe("open"));
  });

  it("gives focus to the screen shown when Back dismisses it after the control it had is gone", async () => {
    const model = await shell();
    await act(() => setFocus("open-slowly"));
    await press(KEY.enter);
    act(() => loading.finish());
    await waitFor(() => expect(getCurrentFocusKey()).toBe("play"));
    act(() => model.tell("Couldn’t save that."));
    await waitFor(() => expect(getCurrentFocusKey()).not.toBe("play"));
    act(() => loading.reload());
    expect(screen.queryByRole("button", { name: "Play" })).toBeNull();
    act(() => void dispatch("back"));
    await waitFor(() => expect(screen.queryByRole("alert")).toBeNull());
    expect(getCurrentFocusKey()).not.toBe("play");
    act(() => loading.finish());
    await waitFor(() => expect(getCurrentFocusKey()).toBe("play"));
    act(() => void dispatch("back"));
    await waitFor(() => expect(getCurrentFocusKey()).toBe("open-slowly"));
    await act(() => setFocus("open"));
  });

  it("is dismissed by Back, which leaves the screen under it open", async () => {
    const model = await shell();
    await press(KEY.enter);
    await waitFor(() => expect(getCurrentFocusKey()).toBe("play"));
    act(() => model.tell("Couldn’t play it."));
    await waitFor(() => expect(getCurrentFocusKey()).not.toBe("play"));
    act(() => void dispatch("back"));
    await waitFor(() => expect(screen.queryByRole("alert")).toBeNull());
    screen.getByRole("button", { name: "Play" });
    await waitFor(() => expect(getCurrentFocusKey()).toBe("play"));
    act(() => void dispatch("back"));
    await waitFor(() => expect(getCurrentFocusKey()).toBe("open"));
  });
});

describe("Back on Home with a notice up", () => {
  it("dismisses the notice, and is the system's again once it is gone", async () => {
    const model = await shell();
    expect(root).toBe(true);
    act(() => model.tell("Couldn’t save that."));
    await waitFor(() => expect(root).toBe(false));
    act(() => void dispatch("back"));
    await waitFor(() => expect(screen.queryByRole("alert")).toBeNull());
    await waitFor(() => expect(root).toBe(true));
  });
});

describe("Back on Home", () => {
  it("is the system's, unless a screen is pushed or focus rests on another tab", async () => {
    await shell();
    expect(root).toBe(true);
    await act(() => setFocus("tab-search"));
    await waitFor(() => expect(root).toBe(false));
    await act(() => setFocus("tab-home"));
    await waitFor(() => expect(root).toBe(true));
    await act(() => setFocus("open"));
    await press(KEY.enter);
    await waitFor(() => expect(getCurrentFocusKey()).toBe("play"));
    expect(root).toBe(false);
  });
});
