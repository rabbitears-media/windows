// The desktop app from launch: the sign-in card by the model's phase, then the window's sidebar and pages.
import { useEffect, useRef, useSyncExternalStore } from "react";
import { createPortal } from "react-dom";
import type { AppModel } from "../shared/app/model";
import { useModel } from "../shared/ui/model-context";
import { HouseholdView, MismatchView, SignInView, UnencryptedView } from "./screens/sign-in";
import { WhoView } from "./screens/who";
import { Shell } from "./shell";
import { Message, useFocusReturn } from "./ui";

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

const onFullscreen = (l: () => void) => {
  document.addEventListener("fullscreenchange", l);
  return () => document.removeEventListener("fullscreenchange", l);
};

/**
 * A line to read until OK, which takes focus and gives it back where it was when the notice goes.
 * Only the full-screen element's subtree is drawn, so it is shown inside that when there is one.
 */
function Notice({ text, onDone }: { text: string; onDone(): void }) {
  const ok = useRef<HTMLButtonElement>(null);
  useFocusReturn(ok);
  const host = useSyncExternalStore(
    onFullscreen,
    () => document.fullscreenElement ?? document.body,
  );
  // Moving the card to another element drops the focus it held.
  useEffect(() => ok.current?.focus(), [host]);
  return createPortal(
    <div className="card notice" role="alert">
      <span>{text}</span>
      <button ref={ok} className="primary" onClick={onDone}>
        OK
      </button>
    </div>,
    host,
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
