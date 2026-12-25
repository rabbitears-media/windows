import { readFileSync, readdirSync, statSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { parse } from "yaml";

// Vitest runs from the repository root.
const root = process.cwd();
const core = JSON.parse(
  readFileSync(join(root, "node_modules/@rabbit-ears/core/package.json"), "utf8"),
) as { version: string };
const spec = parse(readFileSync(join(root, "openapi.yaml"), "utf8")) as {
  info: { version: string };
  paths: Record<string, Record<string, unknown>>;
};

function sources(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name);
    return statSync(path).isDirectory() ? sources(path) : /\.tsx?$/.test(name) ? [path] : [];
  });
}

describe("the server release the app is built against", () => {
  it("is the core package's", () => {
    expect(spec.info.version).toBe(core.version);
  });

  it("has every operation the app calls", () => {
    const calls = sources(join(root, "src")).flatMap((file) =>
      [...readFileSync(file, "utf8").matchAll(/\.(GET|PUT|POST|DELETE|PATCH)\(\s*"([^"]+)"/g)].map(
        ([, method, path]) => `${method} ${path}`,
      ),
    );
    expect(calls.length).toBeGreaterThan(0);
    const missing = calls.filter((c) => {
      const [method, path] = c.split(" ");
      return !spec.paths[path]?.[method.toLowerCase()];
    });
    expect(missing).toEqual([]);
  });
});
