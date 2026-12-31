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

describe("a detail page's title", () => {
  it("takes its own weight and spacing over a page's heading", () => {
    drawn(`<div class="page"><h1 class="detail-title">Arrival</h1></div>`);
    const title = getComputedStyle(document.querySelector("h1")!);
    expect(title.fontSize).toBe("72px");
    expect(title.fontWeight).toBe("600");
    expect(title.marginBottom).toBe("0px");
  });

  it("is smaller in a season's side column", () => {
    drawn(
      `<div class="page season"><div class="season-side"><h1 class="detail-title">Fall</h1></div></div>`,
    );
    expect(getComputedStyle(document.querySelector("h1")!).fontSize).toBe("52px");
  });
});

describe("a link in a season's side column", () => {
  it("draws as any link, flush with the column's center", () => {
    const html = (focused: string) =>
      `<div class="season-side"><div class="btn link${focused}">The Show</div></div>`;
    drawn(html(""));
    let link = getComputedStyle(document.querySelector(".link")!);
    expect(link.backgroundColor).toBe("rgba(0, 0, 0, 0)");
    expect(link.color).toBe("rgb(199, 199, 204)");
    expect(link.marginLeft).toBe("0px");
    drawn(html(" focused"));
    link = getComputedStyle(document.querySelector(".link")!);
    expect(link.backgroundColor).toBe("rgb(242, 242, 247)");
    expect(link.color).toBe("rgb(0, 0, 0)");
    expect(link.transform).toBe("none");
  });
});

describe("a row of tiles", () => {
  it("scrolls a focused tile to the gutter, not the screen's edge", () => {
    const s = drawn(`<div class="strip-list"></div>`);
    expect(s.getPropertyValue("scroll-padding-inline")).toBe("96px");
  });
});
