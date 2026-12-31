import { possessive } from "@rabbit-ears/core/format";
import { Reporter } from "@rabbit-ears/core/report";
import { render, screen } from "@testing-library/react";
import { readFileSync, readdirSync, statSync } from "node:fs";
import { join } from "node:path";
import { describe, expect, it } from "vitest";
import { WhoView } from "../src/desktop/screens/who";
import { AppModel } from "../src/shared/app/model";
import { ModelProvider } from "../src/shared/ui/model-context";
import { WhoScreen } from "../src/xbox/screens/who";
import { fakeServer, renderScreen } from "./support";

const root = process.cwd();
const cases = (
  JSON.parse(readFileSync(join(root, "test/resources/possessive.json"), "utf8")) as {
    cases: { case: string; name: string; possessive: string }[];
  }
).cases;

function sources(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name);
    return statSync(path).isDirectory() ? sources(path) : /\.tsx?$/.test(name) ? [path] : [];
  });
}

const ADA = { id: "0190a000-0000-7000-8000-00000000000a", name: "Ada", hasPin: false };
const CHRIS = { id: "0190a000-0000-7000-8000-00000000000c", name: "Chris", hasPin: false };

/** A model signed in with Me as given: Ada and Chris, Chris the owner, and the household passed. */
async function signedIn(me: Record<string, unknown>) {
  const server = fakeServer({});
  const model = new AppModel({
    storage: { get: () => undefined, set: () => {} },
    reporter: new Reporter(),
    fetch: server.fetch,
    deviceModel: "Xbox",
    client: "xbox",
  });
  await model.signedIn(
    { base: "http://s", encrypted: true, health: { version: "0.63.0", status: "ok" } } as never,
    { token: "t", me: { profiles: [ADA, CHRIS], account: { name: "Ada" }, ...me } } as never,
  );
  return model;
}

const DEN = { household: { id: "h1", name: "The Den", adultId: CHRIS.id } };

describe("possessive", () => {
  it.each(cases)("$case", ({ name, possessive: want }) => {
    expect(possessive(name)).toBe(want);
  });

  it("is the only place the app forms one", () => {
    const handWritten = sources(join(root, "src")).flatMap((file) =>
      readFileSync(file, "utf8")
        .split("\n")
        .filter((line) => /\}[’']/.test(line))
        .map((line) => `${file}: ${line.trim()}`),
    );
    expect(handWritten).toEqual([]);
  });
});

describe("the household Who's watching names", () => {
  it("is the household's own name", async () => {
    expect((await signedIn(DEN)).householdLabel).toBe("The Den");
  });

  it("is its owner's household while the household is unknown", async () => {
    expect((await signedIn({})).householdLabel).toBe("Ada’s household");
  });

  it("shows on the desktop", async () => {
    render(
      <ModelProvider model={await signedIn(DEN)}>
        <WhoView />
      </ModelProvider>,
    );
    screen.getByText(/^This device is in The Den\./);
  });

  it("names a profile on the desktop by its name alone, not its monogram", async () => {
    render(
      <ModelProvider model={await signedIn(DEN)}>
        <WhoView />
      </ModelProvider>,
    );
    expect(screen.getByRole("button", { name: "Ada" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Chris" })).toBeTruthy();
  });

  it("shows on the Xbox", async () => {
    renderScreen(await signedIn(DEN), <WhoScreen />);
    screen.getByText("This Xbox is in The Den.");
  });
});
