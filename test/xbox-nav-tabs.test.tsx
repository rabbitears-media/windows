import { getCurrentFocusKey, setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { dispatch } from "../src/xbox/nav";
import { Shell } from "../src/xbox/shell";
import { browsing, page } from "./support";

const mounts = vi.hoisted(() => [] as string[]);

// Four tabs, each a screen with one control that notes each time it is drawn anew.
vi.mock("../src/xbox/routes", async () => {
  const { useEffect } = await import("react");
  const { Button, FocusGroup } = await import("../src/xbox/focus");
  const screen = (key: string) =>
    function Screen() {
      useEffect(() => void mounts.push(key), []);
      return (
        <FocusGroup>
          <Button title={`In ${key}`} focusKey={`${key}-control`} />
        </FocusGroup>
      );
    };
  const tab = (key: string) => ({ key, title: key, screen: screen(key) });
  return { TABS: ["home", "movies", "tv", "search"].map(tab), ROUTES: {} };
});

const DOWN = 40;

/** A controller press, past the navigation's key throttle. */
async function press(keyCode: number) {
  await new Promise((r) => setTimeout(r, 100));
  act(() => void fireEvent.keyDown(window, { keyCode }));
  act(() => void fireEvent.keyUp(window, { keyCode }));
}

const rest = () => act(() => new Promise((r) => setTimeout(r, 400)));

async function shell() {
  startFocus();
  mounts.length = 0;
  const { model } = await browsing({ "GET /libraries": page([]) });
  render(
    <ModelProvider model={model}>
      <Shell />
    </ModelProvider>,
  );
  await act(() => setFocus("tab-home"));
  expect(mounts).toEqual(["home"]);
}

const selected = () =>
  screen.getByRole("tab", { selected: true, hidden: true }).textContent?.trim();

afterEach(cleanup);

describe("the tab bar", () => {
  it("shows a tab once focus rests on it, drawing none it passes over", async () => {
    await shell();
    for (const tab of ["movies", "tv", "search"]) await act(() => setFocus(`tab-${tab}`));
    expect(selected()).toBe("home");
    await rest();
    expect(selected()).toBe("search");
    expect(mounts).toEqual(["home", "search"]);
  });

  it("shows the tab focused at once when Down leaves the bar for its screen", async () => {
    await shell();
    await act(() => setFocus("tab-movies"));
    await press(DOWN);
    expect(selected()).toBe("movies");
    expect(mounts).toEqual(["home", "movies"]);
  });

  it("goes back to Home on B from a tab focus has not rested on", async () => {
    await shell();
    await act(() => setFocus("tab-movies"));
    let handled = false;
    act(() => void (handled = dispatch("back")));
    expect(handled).toBe(true);
    await waitFor(() => expect(getCurrentFocusKey()).toBe("tab-home"));
    await rest();
    expect(selected()).toBe("home");
    expect(mounts).toEqual(["home"]);
  });

  it("shows a tab clicked at once", async () => {
    await shell();
    fireEvent.click(screen.getByRole("tab", { name: "tv", hidden: true }));
    expect(selected()).toBe("tv");
  });
});
