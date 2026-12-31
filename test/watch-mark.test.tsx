import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { WatchMark as DesktopMark } from "../src/desktop/ui";
import { WatchMark as XboxMark } from "../src/xbox/icon";

const marks = (Mark: typeof XboxMark, size: number) =>
  [0, 30, 70, 100].map((step) => render(<Mark step={step} size={size} />).container.innerHTML);

describe("WatchMark", () => {
  it("draws the Xbox's mark with its stroke", () => {
    expect(marks(XboxMark, 28)).toMatchInlineSnapshot(`
      [
        "<svg class="watch-mark" width="28" height="28" viewBox="0 0 24 24" aria-label="Unwatched"><circle cx="12" cy="12" r="10" fill="currentColor" stroke="currentColor" stroke-width="2"></circle></svg>",
        "<svg class="watch-mark" width="28" height="28" viewBox="0 0 24 24" aria-label="30% watched"><circle cx="12" cy="12" r="10" fill="none" stroke="currentColor" stroke-width="2"></circle><path d="M12 12 L12 2 A10 10 0 1 1 2.49 15.09 Z" fill="currentColor"></path></svg>",
        "<svg class="watch-mark" width="28" height="28" viewBox="0 0 24 24" aria-label="70% watched"><circle cx="12" cy="12" r="10" fill="none" stroke="currentColor" stroke-width="2"></circle><path d="M12 12 L12 2 A10 10 0 0 1 21.51 15.09 Z" fill="currentColor"></path></svg>",
        "<svg class="watch-mark" width="28" height="28" viewBox="0 0 24 24" aria-label="Watched"><circle cx="12" cy="12" r="10" fill="none" stroke="currentColor" stroke-width="2"></circle></svg>",
      ]
    `);
  });

  it("draws the desktop's mark with its stroke", () => {
    expect(marks(DesktopMark, 12)).toMatchInlineSnapshot(`
      [
        "<svg class="watch-mark" width="12" height="12" viewBox="0 0 24 24" aria-label="Unwatched"><circle cx="12" cy="12" r="10" fill="currentColor" stroke="currentColor" stroke-width="2.5"></circle></svg>",
        "<svg class="watch-mark" width="12" height="12" viewBox="0 0 24 24" aria-label="30% watched"><circle cx="12" cy="12" r="10" fill="none" stroke="currentColor" stroke-width="2.5"></circle><path d="M12 12 L12 2 A10 10 0 1 1 2.49 15.09 Z" fill="currentColor"></path></svg>",
        "<svg class="watch-mark" width="12" height="12" viewBox="0 0 24 24" aria-label="70% watched"><circle cx="12" cy="12" r="10" fill="none" stroke="currentColor" stroke-width="2.5"></circle><path d="M12 12 L12 2 A10 10 0 0 1 21.51 15.09 Z" fill="currentColor"></path></svg>",
        "<svg class="watch-mark" width="12" height="12" viewBox="0 0 24 24" aria-label="Watched"><circle cx="12" cy="12" r="10" fill="none" stroke="currentColor" stroke-width="2.5"></circle></svg>",
      ]
    `);
  });
});
