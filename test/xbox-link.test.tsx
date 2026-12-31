// The Xbox's link screen: one code at a time, with that code's own QR image.
import { Reporter } from "@rabbit-ears/core/report";
import { act, cleanup, fireEvent, screen, waitFor } from "@testing-library/react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { AppModel } from "../src/shared/app/model";
import type { Found } from "../src/shared/app/server";
import { SignInScreen } from "../src/xbox/screens/sign-in";
import { fakeServer, renderScreen, type Answer } from "./support";

const FOUND = {
  base: "http://s",
  encrypted: true,
  health: { version: "0.61.1", status: "ok", serverName: "Den" },
} as unknown as Found;

/** The link screen on a server that hands out link n, expiring at expiresAt, on the nth POST; each QR image waits to be let go. */
function linkScreen(expiresAt: string, routes: Record<string, Answer> = {}) {
  let made = 0;
  // A token of its own for each screen: the app keeps images by address across screens.
  const screenful = ++screens;
  const server = fakeServer({
    "POST /device-links": () => {
      made++;
      return {
        id: `l${made}`,
        code: `CODE-000${made}`,
        link: "/link",
        expiresAt,
        pollToken: `t${screenful}-${made}`,
      };
    },
    "GET /device-links/l1/qr": () => new Response("png"),
    "GET /device-links/l2/qr": () => new Response("png"),
    ...routes,
  });
  const images = new Map<string, () => void>();
  const model = new AppModel({
    storage: { get: () => undefined, set: () => {} },
    reporter: new Reporter(),
    fetch: (req) => {
      const qr = /device-links\/(\w+)\/qr/.exec(req.url)?.[1];
      if (!qr) return server.fetch(req);
      return new Promise<void>((r) => images.set(qr, r)).then(() => server.fetch(req));
    },
    deviceModel: "Xbox",
    client: "xbox",
  });
  renderScreen(model, <SignInScreen found={FOUND} />);
  /** Lets link id's QR image answer. */
  const image = (id: string) =>
    act(async () => {
      await waitFor(() => expect(images.has(id)).toBe(true));
      images.get(id)!();
    });
  return { ...server, model, image };
}

const code = () => screen.findByTestId("link-code").then((e) => e.textContent);
const later = (minutes: number) => new Date(Date.now() + minutes * 60_000).toISOString();

let screens = 0;
let objects = 0;
beforeEach(() => {
  objects = 0;
  URL.createObjectURL = vi.fn(() => `blob:${++objects}`);
});

describe("the link screen", () => {
  it("keeps its code through a password sign-in and back", async () => {
    const { to } = linkScreen(later(10));
    expect(await code()).toBe("CODE");
    fireEvent.click(screen.getByRole("button", { name: "Sign in with a password instead" }));
    fireEvent.click(screen.getByRole("button", { name: "Link with a code instead" }));
    await screen.findByText("Link this Xbox");
    expect(to("/device-links")).toHaveLength(1);
  });

  it("asks for a code under the machine's own name the shell gives", async () => {
    const shell = globalThis as { rabbitEarsDeviceName?: string };
    shell.rabbitEarsDeviceName = "Den Xbox";
    try {
      const { to } = linkScreen(later(10));
      await code();
      expect(to("/device-links")[0].body).toMatchObject({ deviceName: "Den Xbox" });
    } finally {
      delete shell.rabbitEarsDeviceName;
    }
  });

  it("offers a new code only once the code can no longer be used", async () => {
    linkScreen(later(10));
    await code();
    expect(screen.queryByRole("button", { name: "Get a new code" })).toBeNull();
    cleanup();
    linkScreen(later(-1));
    await code();
    screen.getByRole("button", { name: "Get a new code" });
  });

  it("announces a code that expired, and not the countdown", async () => {
    linkScreen(later(10));
    await code();
    screen.getByText(/^Waiting for approval/);
    expect(screen.queryByRole("alert")).toBeNull();
    cleanup();
    linkScreen(later(-1));
    await code();
    expect((await screen.findByRole("alert")).textContent).toBe("This code expired.");
  });

  it("shows only the current code's QR, however late an older one's arrives", async () => {
    const { image } = linkScreen(later(-1));
    await screen.findByText("0001");
    fireEvent.click(await screen.findByRole("button", { name: "Get a new code" }));
    await screen.findByText("0002");
    await image("l1");
    expect(screen.queryByRole("img", { name: "Code to scan" })).toBeNull();
    await image("l2");
    await waitFor(() =>
      expect(screen.getByRole("img", { name: "Code to scan" }).getAttribute("src")).toBe("blob:2"),
    );
  });

  it("signs in to the household the adult approved it in, never asking which", async () => {
    vi.useFakeTimers();
    try {
      const { model, to } = linkScreen(later(10), {
        "GET /device-links/l1": {
          status: "approved",
          expiresAt: later(10),
          signIn: {
            token: "device-token",
            me: { profiles: [{ id: "p1", name: "Avery" }], device: { householdId: "h2" } },
            households: [
              { id: "h1", name: "Avery" },
              { id: "h2", name: "Helga" },
            ],
          },
        },
        "POST /me/lock": null,
      });
      await vi.waitFor(() => screen.getByTestId("link-code"));
      await act(() => vi.advanceTimersByTimeAsync(5_000));
      await vi.waitFor(() => expect(model.phase.kind).toBe("who"));
      expect(to("/me/household")).toEqual([]);
    } finally {
      vi.useRealTimers();
    }
  });
});
