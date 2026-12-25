import { readFileSync } from "node:fs";
import { containerStep, titleStep } from "@rabbit-ears/core/watched";
import { describe, expect, it } from "vitest";

// The server's fixtures/watch-step.json at the release openapi.yaml names, which every client's tests check.
const cases = JSON.parse(readFileSync("test/resources/watch-step.json", "utf8")) as {
  titles: {
    name: string;
    watched: boolean;
    positionMs: number;
    durationMs: number | null;
    step: number;
  }[];
  containers: { name: string; total: number; watched: number; started: boolean; step: number }[];
};

describe("a title's watch step", () => {
  it.each(cases.titles)("$name is $step", (c) => {
    expect(titleStep(c.watched, c.positionMs, c.durationMs)).toBe(c.step);
  });
});

describe("a container's watch step", () => {
  it.each(cases.containers)("$name is $step", (c) => {
    expect(containerStep({ total: c.total, watched: c.watched, started: c.started })).toBe(c.step);
  });
});
