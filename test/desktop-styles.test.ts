import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

const css = readFileSync("src/desktop/browse.css", "utf8");

/** The rules for a screen with no hover, as on a tablet with no mouse or touchpad. */
const NO_HOVER = /@media \(hover: none\) \{((?:[^{}]*\{[^{}]*\})*)[^{}]*\}/;

/** Each innermost rule: its selectors and what it declares. */
const parse = (text: string) =>
  [...text.matchAll(/([^{}]+)\{([^{}]*)\}/g)].map(([, selectors, body]) => ({
    selectors: selectors.split(",").map((s) => s.trim()),
    body,
  }));

const rules = parse(css.replace(NO_HOVER, ""));
const noHover = parse(css.match(NO_HOVER)?.[1] ?? "");

const isPlay = (r: { selectors: string[] }) => r.selectors.some((s) => s.endsWith(".tile-play"));
const blurred = (r: { body: string }) => /backdrop-filter:\s*blur/.test(r.body);

describe("a card's play button", () => {
  it("is blurred behind only where it shows", () => {
    const play = rules.filter(isPlay);
    const hidden = play.filter((r) => /opacity:\s*0;/.test(r.body));
    const shown = play.filter((r) => /opacity:\s*1;/.test(r.body));
    expect(hidden.length).toBeGreaterThan(0);
    expect(shown.length).toBeGreaterThan(0);
    expect(hidden.filter(blurred)).toEqual([]);
    expect(shown.every(blurred)).toBe(true);
  });

  it("shows on every card unblurred where nothing hovers", () => {
    const play = noHover.filter(isPlay);
    expect(play.some((r) => /opacity:\s*1;/.test(r.body))).toBe(true);
    expect(play.filter(blurred)).toEqual([]);
  });

  it("takes a click or tap only where it shows, so a tap on unrevealed art opens the title", () => {
    const takes = (r: { body: string }) => /pointer-events:\s*auto;/.test(r.body);
    const play = rules.filter(isPlay);
    const hidden = play.filter((r) => /opacity:\s*0;/.test(r.body));
    const shown = play.filter((r) => /opacity:\s*1;/.test(r.body));
    expect(hidden.every((r) => /pointer-events:\s*none;/.test(r.body))).toBe(true);
    expect(shown.every(takes)).toBe(true);
    expect(noHover.filter(isPlay).every(takes)).toBe(true);
  });
});

describe("the player's Play button", () => {
  it("is blurred behind only while the controls show, as they hide by opacity alone", () => {
    const big = rules
      .filter((r) => /backdrop-filter:\s*blur/.test(r.body))
      .flatMap((r) => r.selectors.filter((s) => s.endsWith(".player-icon.big")));
    expect(big.length).toBeGreaterThan(0);
    expect(big.filter((s) => !s.includes(".player-overlay:not(.hidden)"))).toEqual([]);
  });
});

describe("the player's track menus", () => {
  it("cap their height to the window and scroll, as the player clips what rises past it", () => {
    const menu = rules.find((r) => r.selectors.includes(".player-menu"));
    expect(menu?.body).toMatch(/max-height:\s*calc\(100vh - \d+px\);/);
    expect(menu?.body).toMatch(/overflow-y:\s*auto;/);
  });
});

describe("the Keyboard shortcuts sheet", () => {
  it("caps its height to the window and scrolls, so Done stays reachable at the minimum size", () => {
    const sheet = rules.find((r) => r.selectors.includes(".shortcuts"));
    expect(sheet?.body).toMatch(/max-height:\s*calc\(100vh - \d+px\);/);
    expect(sheet?.body).toMatch(/overflow-y:\s*auto;/);
  });
});

describe("the toolbar Search field", () => {
  it("draws its focus ring after the rule that clears the input outline", () => {
    const theme = readFileSync("src/desktop/theme.css", "utf8");
    const cleared = theme.indexOf(".search input {");
    const ring = theme.search(/\.search input:focus-visible \{[^}]*outline:\s*2px solid/);
    expect(cleared).toBeGreaterThan(-1);
    expect(ring).toBeGreaterThan(cleared);
  });
});
