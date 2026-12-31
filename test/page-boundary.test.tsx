// A page that fails to draw: its error in place of it, reported, while the shell around it stays
// usable, in both apps.
import { getCurrentFocusKey, setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { ApiError, ok } from "@rabbit-ears/core";
import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { useEffect, useState } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { Shell as DesktopShell } from "../src/desktop/shell";
import { useModel } from "../src/shared/ui/model-context";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { dispatch } from "../src/xbox/nav";
import { Shell as XboxShell } from "../src/xbox/shell";
import { browsing, page } from "./support";

const crash = vi.hoisted(() => ({ error: undefined as unknown }));

function Broken(): never {
  throw crash.error;
}

/** Reads a listing as it opens, a signed-in request like any page's. */
function Fine() {
  const model = useModel();
  useEffect(() => void ok(model.api.GET("/items")), [model]);
  return <p>Fine</p>;
}

vi.mock("../src/xbox/routes", async () => {
  const { Button, FocusGroup } = await import("../src/xbox/focus");
  const { useNav } = await import("../src/xbox/nav");
  function Home() {
    const nav = useNav();
    const [broken, setBroken] = useState(false);
    if (broken) Broken();
    return (
      <FocusGroup>
        <Button title="Open" focusKey="open" autoFocus onPress={() => nav.push("broken")} />
        <Button title="Open fine" focusKey="open-fine" onPress={() => nav.push("fine")} />
        <Button title="Break" focusKey="break" onPress={() => setBroken(true)} />
      </FocusGroup>
    );
  }
  return {
    TABS: [
      { key: "home", title: "Home", screen: Home },
      { key: "search", title: "Search", screen: Broken },
    ],
    ROUTES: { broken: Broken, fine: Fine },
  };
});

vi.mock("../src/desktop/routes", async () => {
  const { useContext } = await import("react");
  const { NavContext } = await import("../src/desktop/nav");
  function Home() {
    const nav = useContext(NavContext)!;
    return (
      <>
        <button onClick={() => nav.push("broken")}>Open</button>
        <button onClick={() => nav.push("fine")}>Open fine</button>
      </>
    );
  }
  return {
    SECTIONS: [
      { key: "home", title: "Home", icon: "house", page: Home },
      { key: "movies", title: "Movies", icon: "film", page: Broken },
    ],
    ROUTES: { broken: Broken, fine: Fine },
    FULL_WINDOW: new Set(),
  };
});

const KEY = { enter: 13, left: 37 };

/** A controller press, past the navigation's key throttle, and the moves it settles into. */
async function press(keyCode: number) {
  await new Promise((r) => setTimeout(r, 100));
  fireEvent.keyDown(window, { keyCode });
  fireEvent.keyUp(window, { keyCode });
  await act(() => new Promise((r) => setTimeout(r, 30)));
}

async function app(Shell: typeof XboxShell) {
  startFocus();
  const s = await browsing({
    "GET /libraries": page([]),
    "GET /items": page([]),
    "POST /client-errors": null,
    "POST /auth/sign-out": null,
    "POST /me/lock": null,
  });
  render(
    <ModelProvider model={s.model}>
      <Shell />
    </ModelProvider>,
  );
  await waitFor(() => expect(s.to("/libraries")).toHaveLength(1));
  return s;
}

/** The errors sent to the server's log so far. */
const sent = (s: Awaited<ReturnType<typeof app>>) =>
  s
    .to("/client-errors")
    .flatMap((c) => (c.body as { entries: { context: string; message: string }[] }).entries);

afterEach(() => {
  cleanup();
  crash.error = undefined;
});

describe("on Xbox, a pushed screen that fails to draw", () => {
  it("shows its error in its place, which Back closes, and the next screen's request reports it", async () => {
    crash.error = new Error("Cannot read properties of undefined");
    const s = await app(XboxShell);
    await act(() => setFocus("open"));
    await press(KEY.enter);
    expect(screen.getByRole("alert").textContent).toBe("Cannot read properties of undefined");
    act(() => void dispatch("back"));
    expect(screen.queryByRole("alert")).toBeNull();
    await act(() => setFocus("open"));
    expect(sent(s)).toEqual([]);
    await act(() => setFocus("open-fine"));
    await press(KEY.enter);
    await screen.findByText("Fine");
    await waitFor(() =>
      expect(sent(s)).toEqual([
        expect.objectContaining({
          context: "broken.render",
          message: "Cannot read properties of undefined",
        }),
      ]),
    );
  });

  it("signs out on the server's unauthorized", async () => {
    crash.error = new ApiError("signed out", 401, [], "unauthorized");
    const s = await app(XboxShell);
    await act(() => setFocus("open"));
    await press(KEY.enter);
    await waitFor(() => expect(s.model.phase.kind).toBe("server"));
    expect(s.to("/auth/sign-out")).toHaveLength(1);
  });

  it("opens Who's watching when the device was locked", async () => {
    crash.error = new ApiError("locked", 403, [], "device_locked");
    const s = await app(XboxShell);
    await act(() => setFocus("open"));
    await press(KEY.enter);
    await waitFor(() => expect(s.model.phase.kind).toBe("who"));
    expect(screen.queryByRole("alert")).toBeNull();
  });
});

describe("on Xbox, a tab that fails to draw", () => {
  it("shows its error in its place, with the tab bar in reach", async () => {
    crash.error = new Error("boom");
    await app(XboxShell);
    await act(() => setFocus("open"));
    await act(() => setFocus("break"));
    await press(KEY.enter);
    expect(screen.getByRole("alert").textContent).toBe("boom");
    await waitFor(() => expect(getCurrentFocusKey()).toBe("tab-home"));
    await act(() => new Promise((r) => setTimeout(r, 400)));
    expect(getCurrentFocusKey()).toBe("tab-home");
    expect(document.activeElement).toBe(screen.getByRole("tab", { name: "Home" }));
  });

  it("draws the tab anew once shown again", async () => {
    crash.error = new Error("boom");
    await app(XboxShell);
    await act(() => setFocus("open"));
    await act(() => setFocus("tab-search"));
    await waitFor(() => expect(screen.getByRole("alert").textContent).toBe("boom"));
    expect(getCurrentFocusKey()).toBe("tab-search");
    await press(KEY.left);
    await waitFor(() => expect(screen.queryByRole("alert")).toBeNull());
    screen.getByRole("button", { name: "Open" });
  });
});

describe("on Windows, a page that fails to draw", () => {
  it("shows its error in its place, which Back closes, and the next page's request reports it", async () => {
    crash.error = new Error("Cannot read properties of undefined");
    const s = await app(DesktopShell);
    fireEvent.click(screen.getByRole("button", { name: "Open" }));
    expect(screen.getByRole("alert").textContent).toBe("Cannot read properties of undefined");
    fireEvent.click(screen.getByRole("button", { name: "Back to Home" }));
    expect(screen.queryByRole("alert")).toBeNull();
    expect(sent(s)).toEqual([]);
    fireEvent.click(screen.getByRole("button", { name: "Open fine" }));
    await screen.findByText("Fine");
    await waitFor(() =>
      expect(sent(s)).toEqual([
        expect.objectContaining({
          context: "broken.render",
          message: "Cannot read properties of undefined",
        }),
      ]),
    );
  });

  it("shows a section's error in its place until another section opens", async () => {
    crash.error = new Error("boom");
    await app(DesktopShell);
    fireEvent.click(screen.getByRole("button", { name: "Movies" }));
    expect(screen.getByRole("alert").textContent).toBe("boom");
    fireEvent.click(screen.getByRole("button", { name: "Home" }));
    expect(screen.queryByRole("alert")).toBeNull();
    screen.getByRole("button", { name: "Open" });
  });
});
