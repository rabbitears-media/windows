// The desktop app from launch: the sign-in card by the model's phase, then the window's sidebar and pages.
import { useEffect, useSyncExternalStore } from "react";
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
  return (
    <>
      {screen(model)}
      {notice && (
        <div className="card notice" role="alert">
          <span>{notice}</span>
          <button className="primary" onClick={() => model.tell(undefined)}>
            OK
          </button>
        </div>
      )}
    </>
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
