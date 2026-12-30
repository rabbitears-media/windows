import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

const css = readFileSync("src/desktop/browse.css", "utf8");

/** Each innermost rule: its selectors and what it declares. */
const rules = [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)].map(([, selectors, body]) => ({
  selectors: selectors.split(",").map((s) => s.trim()),
  body,
}));

describe("a card's play button", () => {
  it("is blurred behind only where it shows", () => {
    const play = rules.filter((r) => r.selectors.some((s) => s.endsWith(".tile-play")));
    const blurred = (r: { body: string }) => /backdrop-filter:\s*blur/.test(r.body);
    const hidden = play.filter((r) => /opacity:\s*0;/.test(r.body));
    const shown = play.filter((r) => /opacity:\s*1;/.test(r.body));
    expect(hidden.length).toBeGreaterThan(0);
    expect(shown.length).toBeGreaterThan(0);
    expect(hidden.filter(blurred)).toEqual([]);
    expect(shown.every(blurred)).toBe(true);
  });
});
