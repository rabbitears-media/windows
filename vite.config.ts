import { execSync } from "node:child_process";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vitest/config";
import pkg from "./package.json" with { type: "json" };

// M.m from package.json, N the commit count, stamped at build time and never committed.
const commits = (() => {
  try {
    return execSync("git rev-list --count HEAD", { stdio: ["ignore", "pipe", "ignore"] })
      .toString()
      .trim();
  } catch {
    return "0";
  }
})();
const version = pkg.version.replace(/\.0$/, `.${commits}`);

export default defineConfig({
  plugins: [react()],
  // The Xbox shell serves dist/ from a folder, so every asset path is relative.
  base: "./",
  define: { __APP_VERSION__: JSON.stringify(version) },
  build: {
    target: "chrome120",
    outDir: "dist",
    rollupOptions: { input: { xbox: "xbox.html", desktop: "desktop.html" } },
  },
  test: {
    environment: "jsdom",
    setupFiles: ["test/setup.ts"],
    include: ["test/**/*.test.{ts,tsx}"],
    // The core package's modules import each other without extensions, which only a bundler resolves.
    server: { deps: { inline: ["@rabbit-ears/core"] } },
  },
});
