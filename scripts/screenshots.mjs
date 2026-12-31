// Shoots the Xbox store set at 1920x1080 into screenshots/xbox/, then the
// Windows desktop set at 1440x900 into screenshots/windows/, from the server
// SCREENSHOTS_SERVER names, as the profile of SCREENSHOTS_EMAIL, in headless
// Chromium.
//
//   node scripts/screenshots.mjs [shots, e.g. 01,05]
//
// The app runs from dist/ as the shells run it, but in a browser whose web
// security is off: that stands in for the shell, which makes the page's API
// requests natively. The Xbox browser profile is kept in build/screenshots/, so
// the app stays signed in between runs and adds no devices to the server. Only
// when it shows the server screen does it sign in again: the server, then the
// code the app shows, which this script approves as SCREENSHOTS_EMAIL, so no
// password is ever typed in the app. The script's own API sign-in is kept
// between runs too, and the desktop page starts signed in with it, so it adds
// no device either. The server is left as found: the movie's resume position
// at 2:48. Each step waits for the screen it expects (`data-ready`, written by
// src/shared/ui/ready.ts); one that does not come in time fails the run.
import { createServer } from "node:http";
import { mkdir, readFile, rename, writeFile } from "node:fs/promises";
import { extname, join, normalize } from "node:path";
import { chromium } from "@playwright/test";

const root = new URL("..", import.meta.url).pathname;
const only = process.argv[2]?.split(",");
const missing = ["SCREENSHOTS_SERVER", "SCREENSHOTS_EMAIL", "SCREENSHOTS_PASSWORD"].filter(
  (n) => !process.env[n],
);
if (missing.length) {
  console.error(
    `screenshots: ${missing.join(" ")} not set; copy .envrc.local.sample to .envrc.local`,
  );
  process.exit(1);
}
const server = process.env.SCREENSHOTS_SERVER.replace(/\/+$/, "");
const api = `${server}/api/v2`;
// The demo's title and resume position; a server without them names its own.
const movieTitle = process.env.SCREENSHOTS_MOVIE ?? "Sprite Fright";
const resumeMs = Number(process.env.SCREENSHOTS_RESUME_MS ?? 168000);
const state = join(root, "build/screenshots");
const out = join(root, "screenshots/xbox");
const windowsOut = join(root, "screenshots/windows");
// A fixed origin, so the kept browser profile's sign-in is found again.
const PORT = 47911;

async function call(token, method, path, body) {
  const res = await fetch(api + path, {
    method,
    headers: { Authorization: `Bearer ${token}`, "Content-Type": "application/json" },
    body: body && JSON.stringify(body),
    signal: AbortSignal.timeout(30_000),
  });
  if (!res.ok) throw new Error(`${method} ${path}: ${res.status} ${await res.text()}`);
  return res.status === 204 ? undefined : res.json();
}

/** The account's token and Me, from the sign-in kept in build/screenshots while the server takes it. */
async function session() {
  const file = join(state, "host.token");
  const kept = await readFile(file, "utf8").catch(() => "");
  if (kept) {
    const me = await call(kept.trim(), "GET", "/me").catch(() => undefined);
    if (me) return { token: kept.trim(), me };
  }
  const res = await fetch(`${api}/auth/sign-in`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({
      email: process.env.SCREENSHOTS_EMAIL,
      password: process.env.SCREENSHOTS_PASSWORD,
      deviceName: "Store screenshots",
      platform: "web",
    }),
    signal: AbortSignal.timeout(30_000),
  });
  if (!res.ok) throw new Error(`sign-in: ${res.status} ${await res.text()}`);
  const { token, me } = await res.json();
  await writeFile(file, token, { mode: 0o600 });
  return { token, me };
}

const TYPES = {
  ".html": "text/html",
  ".js": "text/javascript",
  ".css": "text/css",
  ".png": "image/png",
  ".svg": "image/svg+xml",
  ".json": "application/json",
};

/** dist/ on PORT, as the shell's virtual host serves it. */
function serveDist() {
  const dist = join(root, "dist");
  const http = createServer(async (req, res) => {
    const path = normalize(decodeURIComponent(new URL(req.url, "http://x").pathname)).replace(
      /^\/+/,
      "",
    );
    try {
      const body = await readFile(join(dist, path || "xbox.html"));
      res.writeHead(200, {
        "Content-Type": TYPES[extname(path)] ?? "application/octet-stream",
        // The kept browser profile must load each build afresh.
        "Cache-Control": "no-store",
      });
      res.end(body);
    } catch {
      res.writeHead(404).end();
    }
  });
  return new Promise((resolve) => http.listen(PORT, "127.0.0.1", () => resolve(http)));
}

await mkdir(state, { recursive: true });
await mkdir(out, { recursive: true });
await mkdir(windowsOut, { recursive: true });
const { token, me } = await session();
const profileId = me.activeProfileId;
// Who's watching names each profile's tile by its name; the shots are the account's active profile's.
const profileName = me.profiles?.find((p) => p.id === profileId)?.name;
if (!profileName) throw new Error("screenshots: the account has no active profile");
const found = await call(token, "GET", `/search?q=${encodeURIComponent(movieTitle)}`);
const movie = found.movies?.find((m) => (m.metadata?.title ?? m.parsedTitle) === movieTitle);
if (!movie) throw new Error(`screenshots: the server lacks ${movieTitle}`);
const editionId = (await call(token, "GET", `/items/${movie.id}`)).editions?.[0]?.id;
const putPosition = () =>
  call(token, "PUT", `/profiles/${profileId}/watch-state/${movie.id}`, {
    watched: false,
    positionMs: resumeMs,
    ...(editionId ? { editionId } : {}),
  });
await putPosition();

const http = await serveDist();
let linkId;

/** Waits for a screen of page, by its `data-ready` marker's start, and answers the marker. */
async function ready(page, marker, seconds = 30) {
  await page.waitForFunction(
    (m) => m.split("|").some((x) => document.documentElement.dataset.ready?.startsWith(x)),
    marker,
    { timeout: seconds * 1000 },
  );
  return page.evaluate(() => document.documentElement.dataset.ready);
}

/** Writes page as dir/name.png, unless the shot filter leaves it out. */
async function shoot(page, dir, name, settle = 3000) {
  if (only && !only.includes(name.slice(0, 2))) return;
  await page.waitForTimeout(settle);
  const tmp = join(state, `${name}.png`);
  await page.screenshot({ path: tmp });
  await rename(tmp, join(dir, `${name}.png`));
  console.log(`${dir.slice(root.length)}/${name}.png`);
}

async function xbox() {
  const browser = await chromium.launchPersistentContext(join(state, "chromium"), {
    headless: true,
    viewport: { width: 1920, height: 1080 },
    deviceScaleFactor: 1,
    args: ["--disable-web-security", "--autoplay-policy=no-user-gesture-required"],
  });
  try {
    const page = browser.pages()[0] ?? (await browser.newPage());
    page.on("pageerror", (e) => console.error("page:", e.message));
    const press = async (...keys) => {
      for (const k of keys) {
        await page.keyboard.press(k);
        await page.waitForTimeout(400);
      }
    };

    await page.goto(`http://127.0.0.1:${PORT}/xbox.html`);
    let shown = await ready(page, "server|who", 60);
    const kept = await readFile(join(state, "signed-in.server"), "utf8").catch(() => "");
    if (shown === "who" && kept.trim() !== server) {
      await page.evaluate(() => localStorage.clear());
      await page.reload();
      shown = await ready(page, "server", 60);
    }
    if (shown === "server") {
      // A opens the address field, which may hold the kept server; Enter in it checks the address.
      await press("Enter", "ControlOrMeta+A");
      await page.keyboard.type(server);
      await press("Enter");
      if (server.startsWith("http://")) {
        await ready(page, "unencrypted");
        await press("ArrowLeft", "Enter");
      }
      const code = (await ready(page, "link ")).slice("link ".length);
      linkId = (await call(token, "POST", `/link/${code}/approve`)).id;
      await ready(page, "who");
      await writeFile(join(state, "signed-in.server"), server);
    }

    await shoot(page, out, "05-whos-watching");
    await page.click(`[data-testid="profile-${profileName}"]`);
    await ready(page, "home", 60);
    await shoot(page, out, "01-home");
    // Home's hero is the movie in progress: Details is right of Resume.
    await press("ArrowRight", "Enter");
    await ready(page, "detail", 30);
    await shoot(page, out, "02-movie-details");
    await press("Enter");
    await ready(page, "player", 60);
    await page.waitForTimeout(4000);
    await press("ArrowUp");
    await shoot(page, out, "03-player", 500);
    await press("Escape");
  } finally {
    await browser.close();
  }
}

/** The desktop page in a fresh browser, signed in with the script's own token. */
async function windows() {
  const browser = await chromium.launch({
    headless: true,
    args: ["--disable-web-security", "--autoplay-policy=no-user-gesture-required"],
  });
  try {
    const page = await browser.newPage({
      viewport: { width: 1440, height: 900 },
      deviceScaleFactor: 1,
    });
    page.on("pageerror", (e) => console.error("page:", e.message));
    // The keys under which src/shared/app/model.ts keeps its sign-in.
    await page.addInitScript(
      ([base, t]) => {
        if (localStorage.getItem("rabbit-ears.token") === t) return;
        localStorage.setItem("rabbit-ears.server", base);
        localStorage.setItem("rabbit-ears.token", t);
      },
      [server, token],
    );
    await page.goto(`http://127.0.0.1:${PORT}/desktop.html`);
    await ready(page, "who", 60);
    await shoot(page, windowsOut, "05-whos-watching", 1000);
    await page.click(`[data-testid="profile-${profileName}"]`);
    await ready(page, "home", 60);
    // Clear of every card, whose play button shows under the pointer.
    await page.mouse.move(720, 56);
    await shoot(page, windowsOut, "01-home");
    // Home's hero is the movie in progress.
    await page.getByRole("button", { name: "Details", exact: true }).click();
    await ready(page, "detail", 30);
    await shoot(page, windowsOut, "02-movie-details");
    await page.getByRole("button", { name: "Resume", exact: true }).click();
    await ready(page, "player", 60);
    // Paused where it resumed, the controls stay up.
    await page.keyboard.press("k");
    await page.mouse.move(720, 450);
    await shoot(page, windowsOut, "03-player", 1500);
    await page.keyboard.press("Escape");
    await page.waitForTimeout(1000);
  } finally {
    await browser.close();
  }
}

try {
  await xbox();
  // The Xbox's player moved the resume position on.
  await putPosition();
  await windows();
} finally {
  http.close();
  await putPosition().catch(() =>
    console.error("screenshots: could not restore the resume position"),
  );
  if (linkId) await call(token, "DELETE", `/household/device-links/${linkId}`).catch(() => {});
}
