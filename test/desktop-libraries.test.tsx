import { act, render, screen, waitFor } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { Shell } from "../src/desktop/shell";
import { ModelProvider } from "../src/shared/ui/model-context";
import { PROFILE, browsing, json, type Answer } from "./support";

async function shell(libraries: Answer) {
  const s = await browsing({
    "GET /libraries": libraries,
    [`GET /profiles/${PROFILE}/home`]: { rows: [] },
  });
  render(
    <ModelProvider model={s.model}>
      <Shell />
    </ModelProvider>,
  );
  return s.model;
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

  it("keep the kinds read before when the libraries cannot be read again", async () => {
    let failing = false;
    const model = await shell(() =>
      failing
        ? json({ message: "boom" }, 500)
        : { items: [{ id: "l1", kind: "movies", name: "Movies" }] },
    );
    await waitFor(() => expect(sections()).toContain("Movies"));
    const fail = vi.spyOn(model, "fail");
    failing = true;
    act(() => model.announce());
    await waitFor(() => expect(fail).toHaveBeenCalledWith("shell.libraries", expect.anything()));
    expect(sections()).not.toContain("TV");
  });
});
