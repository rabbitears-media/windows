import { act, cleanup, renderHook } from "@testing-library/react";
import { createElement, type ReactNode } from "react";
import { afterEach, describe, expect, it } from "vitest";
import { ModelProvider } from "../src/shared/ui/model-context";
import { useLoad } from "../src/desktop/ui";
import { browsing } from "./support";

afterEach(cleanup);

async function loading() {
  const { model } = await browsing({});
  const reads: { ok: (v: string) => void; fail: (e: Error) => void }[] = [];
  const view = renderHook(
    () => useLoad("test.load", () => new Promise<string>((ok, fail) => reads.push({ ok, fail }))),
    {
      wrapper: ({ children }: { children: ReactNode }) =>
        createElement(ModelProvider, { model, children }),
    },
  );
  return { reads, view };
}

describe("useLoad", () => {
  it("applies the newest read even when an older one answers after it", async () => {
    const { reads, view } = await loading();
    act(() => {
      view.result.current.reload();
      view.result.current.reload();
    });
    await act(async () => reads[1].ok("new"));
    await act(async () => reads[0].ok("old"));
    expect(view.result.current.value).toBe("new");
  });

  it("ignores an older read's failure once a newer one has answered", async () => {
    const { reads, view } = await loading();
    act(() => {
      view.result.current.reload();
      view.result.current.reload();
    });
    await act(async () => reads[1].ok("new"));
    await act(async () => reads[0].fail(new Error("late")));
    expect(view.result.current.failed).toBe(false);
    expect(view.result.current.value).toBe("new");
  });

  it("applies nothing once the read is cancelled", async () => {
    const { reads, view } = await loading();
    let cancel!: () => void;
    act(() => {
      cancel = view.result.current.reload();
    });
    cancel();
    await act(async () => reads[0].ok("late"));
    expect(view.result.current.value).toBeUndefined();
  });
});
