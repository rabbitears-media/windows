import { readFileSync, readdirSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";

// Vitest runs from the repository root.
const root = process.cwd();
const files = readdirSync(root).filter((name) => /^changelog-.+\.json$/.test(name));

it("finds the changelogs", () => {
  expect(files.length).toBeGreaterThan(0);
});

describe.each(files)("%s", (file) => {
  const dates = JSON.parse(readFileSync(join(root, file), "utf8")) as {
    date: string;
    changes: string[];
  }[];

  it("has at most 12 entries a date", () => {
    expect(dates.filter((d) => d.changes.length > 12).map((d) => d.date)).toEqual([]);
  });

  it("has no entry over 80 characters", () => {
    const long = dates.flatMap((d) =>
      d.changes.filter((c) => [...c].length > 80).map((c) => `${d.date}: ${c}`),
    );
    expect(long).toEqual([]);
  });
});
