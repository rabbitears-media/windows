import { getCurrentFocusKey, setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { act, cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { startFocus } from "../src/xbox/focus";
import { ModelProvider } from "../src/shared/ui/model-context";
import { Shell } from "../src/xbox/shell";
import { PROFILE, browsing, json, page, type Answer } from "./support";

const HOME = `GET /profiles/${PROFILE}/home`;
const RIGHT = 39;

/** A controller press, past the navigation's key throttle, and the moves it settles into. */
async function press(keyCode: number) {
  await new Promise((r) => setTimeout(r, 100));
  fireEvent.keyDown(window, { keyCode });
  fireEvent.keyUp(window, { keyCode });
  await act(() => new Promise((r) => setTimeout(r, 30)));
}

afterEach(() => {
  cleanup();
  // As at launch, focus rests on no control.
  setFocus("nowhere");
});

describe("Home with no tile", () => {
  it.each<[string, Answer, string]>([
    ["has no rows", { rows: [] }, "Nothing here yet."],
    ["fails to load", json({ message: "boom" }, 500), "Home isn’t available right now."],
  ])("focuses the tab bar when it %s, so the D-pad reaches the tabs", async (_, home, text) => {
    startFocus();
    const { model } = await browsing({
      "GET /libraries": page([{ id: "l1", kind: "movies", name: "Movies" }]),
      [HOME]: () => home,
    });
    render(
      <ModelProvider model={model}>
        <Shell />
      </ModelProvider>,
    );
    await screen.findByText(text);
    await waitFor(() => expect(getCurrentFocusKey()).toBe("tab-home"));
    await press(RIGHT);
    expect(getCurrentFocusKey()).toMatch(/^tab-(movies|search)$/);
  });
});
