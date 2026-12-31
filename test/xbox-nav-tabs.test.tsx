import { getCurrentFocusKey, setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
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
        <div className="page">
          <FocusGroup>
            <Button title={`In ${key}`} focusKey={`${key}-control`} />
            <Button title={`Also in ${key}`} focusKey={`${key}-other`} />
          </FocusGroup>
        </div>
      );
    };
  const tab = (key: string) => ({ key, title: key, screen: screen(key) });
  return { TABS: ["home", "movies", "tv", "search"].map(tab), ROUTES: {} };
});

const DOWN = 40;
const ENTER = 13;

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
  return model;
}

const selected = () =>
  screen.getByRole("tab", { selected: true, hidden: true }).textContent?.trim();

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

describe("A on a tab", () => {
  it("starts the tab over: scrolled to its top, and entered at its first control", async () => {
    await shell();
    const scrollTo = vi.fn();
    HTMLElement.prototype.scrollTo = scrollTo;
    await act(() => setFocus("home-other"));
    await act(() => setFocus("tab-home"));
    await press(ENTER);
    expect(scrollTo).toHaveBeenCalledWith({ top: 0 });
    expect(getCurrentFocusKey()).toBe("tab-home");
    // As the D-pad enters the screen from the bar.
    await act(() => setFocus("screen-home"));
    expect(getCurrentFocusKey()).toBe("home-control");
  });

  it("shows the tab at once, though focus has not rested on it", async () => {
    await shell();
    await act(() => setFocus("tab-movies"));
    await press(ENTER);
    expect(selected()).toBe("movies");
    expect(mounts).toEqual(["home", "movies"]);
  });
});

describe("the profile button", () => {
  it("is named for the active profile", async () => {
    await shell();
    expect(screen.getByRole("button", { name: "Profile: Avery" })).toBeTruthy();
  });

  it("shows no tab focus passed over on the way to it", async () => {
    await shell();
    for (const tab of ["movies", "tv", "search"]) await act(() => setFocus(`tab-${tab}`));
    await act(() => setFocus("profile"));
    await rest();
    expect(selected()).toBe("home");
    expect(mounts).toEqual(["home"]);
  });

  it("opens Who's watching on a click, as A does", async () => {
    const model = await shell();
    await act(
      async () => void fireEvent.click(screen.getByRole("button", { name: "Profile: Avery" })),
    );
    expect(model.phase.kind).toBe("who");
  });
});
