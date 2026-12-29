// Which features the server has, by its Health, and the gates every supported server passes.
import { describe, expect, it } from "vitest";
import { FEATURES, hasFeature } from "../src/shared/app/features";
import { FLOOR_VERSION, precedes } from "../src/shared/app/mismatch";

const health = { status: "ok", version: "0.61.1" };

describe("hasFeature", () => {
  it("is true only for a name the server lists", () => {
    const newer = { ...health, features: ["diagnostic-report", "future-feature"] };
    expect(hasFeature(newer, "diagnostic-report")).toBe(true);
    expect(hasFeature(newer, "watch-parties")).toBe(false);
  });

  it("is false for a server that lists none, or sends what is no list", () => {
    expect(hasFeature(health, "diagnostic-report")).toBe(false);
    expect(hasFeature({ ...health, features: "diagnostic-report" }, "diagnostic-report")).toBe(
      false,
    );
    expect(hasFeature(undefined, "diagnostic-report")).toBe(false);
  });
});

/** Throws naming each gate every supported server passes: introduced at or before FLOOR_VERSION. */
function noDeadGates(features: Record<string, string>) {
  const dead = Object.entries(features).filter(([, since]) => !precedes(FLOOR_VERSION, since));
  if (dead.length)
    throw new Error(
      `${dead.map(([name, since]) => `${name} (${since})`).join(", ")}: every server from ` +
        `${FLOOR_VERSION}, the oldest this build supports, has it, so the gate is dead code and ` +
        `should be removed.`,
    );
}

describe("FEATURES", () => {
  it("gates only what some supported server lacks", () => {
    noDeadGates(FEATURES);
  });

  it("fails on a gate introduced at or before the oldest supported server", () => {
    expect(() => noDeadGates({ ...FEATURES, synthetic: FLOOR_VERSION })).toThrow(
      "the gate is dead code and should be removed",
    );
    expect(() => noDeadGates({ ...FEATURES, synthetic: "0.51.3" })).toThrow("synthetic (0.51.3)");
    expect(() => noDeadGates({ ...FEATURES, synthetic: "0.52.1" })).not.toThrow();
  });
});
