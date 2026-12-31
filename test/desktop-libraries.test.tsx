import { cleanup, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it } from "vitest";
import { Shell } from "../src/desktop/shell";
import { ModelProvider } from "../src/shared/ui/model-context";
import { PROFILE, browsing, json } from "./support";

afterEach(cleanup);

async function shell(libraries: unknown) {
  const s = await browsing({
    "GET /libraries": () => libraries,
    [`GET /profiles/${PROFILE}/home`]: { rows: [] },
  });
  render(
    <ModelProvider model={s.model}>
      <Shell />
    </ModelProvider>,
  );
}

const sections = () => screen.getByRole("navigation", { name: "Sections" }).textContent;

describe("the sections", () => {
  it("keep TV and Movies when the libraries cannot be read, as their pages say so", async () => {
    await shell(json({ message: "boom" }, 500));
    await waitFor(() => expect(sections()).toContain("Movies"));
    expect(sections()).toContain("TV");
  });

  it("show only the kinds the household has when the libraries are read", async () => {
    await shell({ items: [{ id: "l1", kind: "movies", name: "Movies" }] });
    await waitFor(() => expect(sections()).toContain("Movies"));
    expect(sections()).not.toContain("TV");
  });
});
