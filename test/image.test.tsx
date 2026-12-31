// Server images: in the shell an <img> reads the server's own address, the
// shell adding the device's token; in a plain browser the page reads it with
// the token. A profile shows its initial until its picture has loaded.
import { Reporter } from "@rabbit-ears/core/report";
import { act, fireEvent, render, screen, waitFor } from "@testing-library/react";
import type { ReactElement } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { Avatar } from "../src/desktop/screens/who";
import { AppModel, type Profile } from "../src/shared/app/model";
import type { WebView } from "../src/shared/platform/host";
import { Art } from "../src/shared/ui/image";
import { ModelProvider } from "../src/shared/ui/model-context";
import { Face } from "../src/xbox/screens/who";

const global = globalThis as {
  chrome?: { webview?: WebView };
  IntersectionObserver?: unknown;
  ResizeObserver?: unknown;
};
const createObjectURL = URL.createObjectURL;

afterEach(() => {
  delete global.chrome;
  delete global.IntersectionObserver;
  delete global.ResizeObserver;
  URL.createObjectURL = createObjectURL;
});

const inShell = () =>
  (global.chrome = { webview: { addEventListener: () => {}, postMessage: () => {} } });

/** An IntersectionObserver whose boxes come near the screen when the test says. */
function observer() {
  const watching: ((seen: { isIntersecting: boolean }[]) => void)[] = [];
  global.IntersectionObserver = class {
    constructor(private seen: (seen: { isIntersecting: boolean }[]) => void) {}
    observe() {
      watching.push(this.seen);
    }
    disconnect() {}
  };
  return {
    watching,
    near: () => act(() => watching.forEach((seen) => seen([{ isIntersecting: true }]))),
  };
}

/** A ResizeObserver whose boxes measure what the test says. */
function sizes() {
  const watching: ((sizes: { contentRect: { width: number } }[]) => void)[] = [];
  global.ResizeObserver = class {
    constructor(private size: (sizes: { contentRect: { width: number } }[]) => void) {}
    observe() {
      watching.push(this.size);
    }
    disconnect() {}
  };
  return {
    measure: (width: number) => act(() => watching.forEach((s) => s([{ contentRect: { width } }]))),
  };
}

async function signedIn(ui: ReactElement, features?: string[]) {
  const requests: Request[] = [];
  const model = new AppModel({
    storage: { get: () => undefined, set: () => {} },
    reporter: new Reporter(),
    fetch: async (req) => {
      requests.push(req);
      return new Response(new Uint8Array([137, 80, 78, 71]), { status: 200 });
    },
    deviceModel: "Xbox",
    client: "xbox",
  });
  await model.signedIn(
    {
      base: "http://media.lan:8477",
      encrypted: false,
      health: { version: "0.63.0", features },
    } as never,
    { token: "t", me: { profiles: [], account: { name: "Avery" } } } as never,
  );
  // The art's reads alone, not the sign-in's lock.
  requests.length = 0;
  render(<ModelProvider model={model}>{ui}</ModelProvider>);
  return { requests, img: () => document.querySelector("img") };
}

describe("server art", () => {
  it("in the shell is the server's own address, which the WebView loads as it nears the screen", async () => {
    inShell();
    const { watching } = observer();
    const { requests, img } = await signedIn(<Art path="/artwork/posters/a.jpg" />);
    expect(img()?.getAttribute("src")).toBe("http://media.lan:8477/artwork/posters/a.jpg");
    expect(img()?.getAttribute("loading")).toBe("lazy");
    expect(watching).toEqual([]);
    expect(requests).toEqual([]);
  });

  it("in a browser is read with the device's token", async () => {
    URL.createObjectURL = vi.fn(() => "blob:poster");
    const { requests, img } = await signedIn(<Art path="/artwork/posters/b.jpg" />);
    await waitFor(() => expect(img()?.getAttribute("src")).toBe("blob:poster"));
    expect(requests.map((r) => [r.url, r.headers.get("Authorization")])).toEqual([
      ["http://media.lan:8477/artwork/posters/b.jpg", "Bearer t"],
    ]);
  });

  it("in a browser is read only once its box nears the screen", async () => {
    URL.createObjectURL = vi.fn(() => "blob:poster");
    const { near } = observer();
    const { requests, img } = await signedIn(<Art path="/artwork/posters/c.jpg" />);
    expect(requests).toEqual([]);
    near();
    await waitFor(() => expect(img()?.getAttribute("src")).toBe("blob:poster"));
    expect(requests.map((r) => r.url)).toEqual(["http://media.lan:8477/artwork/posters/c.jpg"]);
  });
});

describe("server art's size", () => {
  const poster = "/api/v2/artwork/posters/a.jpg";

  it("asks a server with artwork-width for the narrowest copy that fills the box", async () => {
    inShell();
    const { measure } = sizes();
    const { img } = await signedIn(<Art path={poster} />, ["artwork-width"]);
    expect(img()).toBeNull();
    measure(220);
    expect(img()?.getAttribute("src")).toBe(`http://media.lan:8477${poster}?width=342`);
    measure(100);
    expect(img()?.getAttribute("src")).toBe(`http://media.lan:8477${poster}?width=342`);
    measure(400);
    expect(img()?.getAttribute("src")).toBe(`http://media.lan:8477${poster}?width=780`);
    measure(1920);
    expect(img()?.getAttribute("src")).toBe(`http://media.lan:8477${poster}`);
  });

  it("asks a server without artwork-width for the image itself", async () => {
    inShell();
    const { measure } = sizes();
    const { img } = await signedIn(<Art path={poster} />, ["list-order"]);
    measure(220);
    expect(img()?.getAttribute("src")).toBe(`http://media.lan:8477${poster}`);
  });

  it("asks for the image itself when the box can't be measured", async () => {
    inShell();
    const { img } = await signedIn(<Art path={poster} />, ["artwork-width"]);
    expect(img()?.getAttribute("src")).toBe(`http://media.lan:8477${poster}`);
  });
});

const avery = {
  id: "0190a000-0000-7000-8000-00000000000a",
  name: "Avery",
  avatarUrl: "/api/v2/profiles/0190a000-0000-7000-8000-00000000000a/avatar",
} as Profile;

describe.each([
  ["Xbox", <Face profile={avery} size={200} />],
  ["desktop", <Avatar profile={avery} size={112} />],
])("a profile's picture on %s", (_, face) => {
  it("shows the initial in the shell until the picture has loaded", async () => {
    inShell();
    const { img } = await signedIn(face);
    screen.getByText("A");
    expect(img()?.style.display).toBe("none");
    fireEvent.load(img()!);
    expect(screen.queryByText("A")).toBeNull();
    expect(img()?.style.display).toBe("");
  });

  it("keeps the initial when the picture fails to load", async () => {
    inShell();
    const { img } = await signedIn(face);
    fireEvent.error(img()!);
    screen.getByText("A");
  });

  it("shows the initial in a browser while the picture is read", async () => {
    const { img } = await signedIn(face);
    screen.getByText("A");
    expect(img()).toBeNull();
  });
});
