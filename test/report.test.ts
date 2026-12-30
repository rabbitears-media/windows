// The app's error reports: what the admin's Logs page reads of this app.
import { describe, expect, it } from "vitest";
import { appReporter } from "../src/shared/platform/report";

/** The batch reporter sends after a signed-in request that succeeds. */
async function sent(reporter: ReturnType<typeof appReporter>) {
  const bodies: unknown[] = [];
  const fetch = reporter.wrap(async (req) => {
    if (req.url.endsWith("/client-errors")) bodies.push(await req.json());
    return new Response(null, { status: 204 });
  });
  await fetch(new Request("http://s/api/v2/me", { headers: { Authorization: "Bearer t" } }));
  await new Promise((r) => setTimeout(r));
  return bodies;
}

describe("error reports", () => {
  it("name this app's version and the system it runs on", async () => {
    const reporter = appReporter(new EventTarget());
    reporter.report("play.title", new Error("offline"));
    expect(await sent(reporter)).toEqual([
      expect.objectContaining({ appVersion: __APP_VERSION__, osVersion: navigator.userAgent }),
    ]);
  });

  it("carry the errors and rejections nothing caught", async () => {
    const target = new EventTarget();
    const reporter = appReporter(target);
    target.dispatchEvent(new ErrorEvent("error", { error: new TypeError("x is undefined") }));
    const rejection = new Event("unhandledrejection");
    Object.assign(rejection, { reason: new Error("lost") });
    target.dispatchEvent(rejection);
    expect(reporter.recent.map((e) => [e.context, e.message])).toEqual([
      ["unhandled", "lost"],
      ["uncaught", "x is undefined"],
    ]);
  });
});
