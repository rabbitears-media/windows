// Enter in a text field submits it as the screen's button does: not while a
// request is pending, and not with the button's fields blank.
import { Reporter } from "@rabbit-ears/core/report";
import { act, fireEvent, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { AppModel } from "../src/shared/app/model";
import type { Found } from "../src/shared/app/server";
import { ServerScreen } from "../src/xbox/screens/server";
import { SignInScreen } from "../src/xbox/screens/sign-in";
import { renderScreen } from "./support";

const FOUND = {
  base: "http://s",
  encrypted: true,
  health: { version: "0.61.1", status: "ok", serverName: "Den" },
} as unknown as Found;

/** A model whose requests never answer, recording the "METHOD path" of each. */
function silent() {
  const sent: string[] = [];
  const model = new AppModel({
    storage: { get: () => undefined, set: () => {} },
    reporter: new Reporter(),
    fetch: (req: Request) => {
      sent.push(`${req.method} ${new URL(req.url).pathname}`);
      return new Promise<Response>(() => {});
    },
    deviceModel: "Xbox",
    client: "xbox",
  });
  return { model, sent };
}

const signIns = (sent: string[]) => sent.filter((r) => r.endsWith("/auth/sign-in")).length;

// A password has no role of its own: its field wrapper, named as the field is, holds it.
const field = (label: string) => screen.getByRole("group", { name: label }).querySelector("input")!;

const enter = async (label: string, value?: string) => {
  const input = field(label);
  if (value !== undefined) fireEvent.change(input, { target: { value } });
  await act(async () => void fireEvent.keyDown(input, { key: "Enter" }));
};

describe("Enter in the Xbox password field", () => {
  const open = () => {
    const world = silent();
    renderScreen(world.model, <SignInScreen found={FOUND} />);
    fireEvent.click(screen.getByRole("button", { name: "Sign in with a password instead" }));
    return world;
  };

  it("sends nothing while the email or the password is blank", async () => {
    const { sent } = open();
    await enter("Password", "hunter2");
    fireEvent.change(field("Email"), {
      target: { value: "a@b.c" },
    });
    fireEvent.change(field("Password"), { target: { value: "" } });
    await enter("Password");
    expect(signIns(sent)).toBe(0);
  });

  it("sends one sign-in however often Enter repeats while it is pending", async () => {
    const { sent } = open();
    fireEvent.change(field("Email"), {
      target: { value: "a@b.c" },
    });
    await enter("Password", "hunter2");
    await enter("Password");
    expect(signIns(sent)).toBe(1);
  });
});

describe("Enter in the Xbox server field", () => {
  it("sends nothing while the address is blank", async () => {
    const { model, sent } = silent();
    renderScreen(model, <ServerScreen />);
    await enter("Server address", "  ");
    expect(sent).toEqual([]);
  });

  it("checks the address once however often Enter repeats while it is pending", async () => {
    const { model, sent } = silent();
    renderScreen(model, <ServerScreen />);
    await enter("Server address", "den.lan");
    await enter("Server address");
    expect(sent).toHaveLength(1);
  });
});
