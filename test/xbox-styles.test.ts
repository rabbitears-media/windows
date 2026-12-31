import { readFileSync } from "node:fs";
import { beforeAll, describe, expect, it } from "vitest";

const ACCENT = "rgb(242, 179, 61)";
const GROUND = "rgb(28, 28, 30)";

/** The page's styles in the order the app loads them: the screens' before the theme. */
beforeAll(() => {
  const style = document.createElement("style");
  style.textContent = ["browse.css", "theme.css"]
    .map((f) => readFileSync(`src/xbox/${f}`, "utf8"))
    .join("\n");
  document.head.append(style);
});

function drawn(html: string) {
  document.body.innerHTML = html;
  return getComputedStyle(document.body.firstElementChild!);
}

describe("a primary button", () => {
  it("is goldenrod with dark text at rest", () => {
    const s = drawn(`<div class="btn btn-primary">Play</div>`);
    expect(s.backgroundColor).toBe(ACCENT);
    expect(s.color).toBe(GROUND);
  });

  it("stays goldenrod when focused, lifted by its scale", () => {
    const s = drawn(`<div class="btn btn-primary focused">Play</div>`);
    expect(s.backgroundColor).toBe(ACCENT);
    expect(s.color).toBe(GROUND);
    expect(s.transform).toBe("scale(1.06)");
  });

  it("leaves other buttons tonal, filled light on focus", () => {
    expect(drawn(`<div class="btn">Trailer</div>`).backgroundColor).toBe(
      "rgba(255, 255, 255, 0.12)",
    );
    expect(drawn(`<div class="btn focused">Trailer</div>`).backgroundColor).toBe(
      "rgb(242, 242, 247)",
    );
  });
});
