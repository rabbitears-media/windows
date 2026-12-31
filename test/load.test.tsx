import { act, renderHook } from "@testing-library/react";
import { createElement, type ReactNode } from "react";
import { describe, expect, it } from "vitest";
import { ModelProvider } from "../src/shared/ui/model-context";
import { useLoad } from "../src/shared/ui/load";
import { browsing } from "./support";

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

  describe("refresh", () => {
    const holding = async () => {
      const { reads, view } = await loading();
      await act(async () => {
        view.result.current.reload();
      });
      await act(async () => reads[0].ok("base"));
      return { reads, view };
    };
    const later = () => {
      let ok!: (v: string) => void;
      return { read: new Promise<string>((r) => (ok = r)), ok };
    };

    it("applies every refresh in the order they started, whichever answers first", async () => {
      const { view } = await holding();
      const [a, b] = [later(), later()];
      const apply = (v: string, r: string) => `${v}>${r}`;
      act(() => {
        void view.result.current.refresh(a.read, apply);
        void view.result.current.refresh(b.read, apply);
      });
      await act(async () => b.ok("new"));
      expect(view.result.current.value).toBe("base");
      await act(async () => a.ok("old"));
      expect(view.result.current.value).toBe("base>old>new");
    });

    it("ignores a refresh that a newer reload overtook", async () => {
      const { reads, view } = await holding();
      const a = later();
      act(() => {
        void view.result.current.refresh(a.read, (v: string, r: string) => `${v}>${r}`);
        view.result.current.reload();
      });
      await act(async () => reads[1].ok("reloaded"));
      await act(async () => a.ok("old"));
      expect(view.result.current.value).toBe("reloaded");
    });

    it("leaves an in-flight reload to apply", async () => {
      const { reads, view } = await holding();
      const a = later();
      act(() => {
        view.result.current.reload();
        void view.result.current.refresh(a.read, (v: string, r: string) => `${v}>${r}`);
      });
      await act(async () => a.ok("patch"));
      await act(async () => reads[1].ok("reloaded"));
      expect(view.result.current.value).toBe("reloaded");
    });
  });
});
