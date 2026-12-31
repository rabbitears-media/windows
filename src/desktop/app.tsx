// The desktop app from launch: the sign-in card by the model's phase, then the window's sidebar and pages.
import { useEffect, useRef, useSyncExternalStore } from "react";
import type { AppModel } from "../shared/app/model";
import { useModel } from "../shared/ui/model-context";
import { HouseholdView, MismatchView, SignInView, UnencryptedView } from "./screens/sign-in";
import { WhoView } from "./screens/who";
import { Shell } from "./shell";
import { Message } from "./ui";

export function App() {
  const model = useModel();
  const notice = useSyncExternalStore(
    (l) => model.subscribe(l),
    () => model.notice,
  );
  useEffect(() => {
    model.start().catch((e) => model.fail("launch", e));
  }, [model]);
  // Registered as the app mounts, ahead of every screen's own, so a stopped Escape never reaches them.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== "Escape" || !model.notice) return;
      e.preventDefault();
      e.stopImmediatePropagation();
      model.tell(undefined);
    };
    window.addEventListener("keydown", onKey, true);
    return () => window.removeEventListener("keydown", onKey, true);
  }, [model]);
  return (
    <>
      {screen(model)}
      {notice && <Notice text={notice} onDone={() => model.tell(undefined)} />}
    </>
  );
}

/** A line to read until OK, which takes focus and gives it back where it was when the notice goes. */
function Notice({ text, onDone }: { text: string; onDone(): void }) {
  const ok = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    const before = document.activeElement;
    ok.current?.focus();
    return () => {
      if (before instanceof HTMLElement && before.isConnected) before.focus();
    };
  }, []);
  return (
    <div className="card notice" role="alert">
      <span>{text}</span>
      <button ref={ok} className="primary" onClick={onDone}>
        OK
      </button>
    </div>
  );
}

function screen(model: AppModel) {
  const phase = model.phase;
  switch (phase.kind) {
    case "starting":
      return <Message text="Loading…" />;
    case "server":
      return <SignInView />;
    case "unencrypted":
      return <UnencryptedView found={phase.found} />;
    case "sign-in":
      return <SignInView found={phase.found} />;
    case "household":
      return <HouseholdView households={phase.households} />;
    case "who":
      return <WhoView />;
    case "browsing":
      return <Shell key={model.profile?.id} />;
    case "mismatched":
      return <MismatchView mismatch={phase.mismatch} />;
  }
}
