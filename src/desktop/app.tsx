// The desktop app from launch: the sign-in card by the model's phase, then the window's sidebar and pages.
import { useEffect } from "react";
import { useModel } from "../shared/ui/model-context";
import { HouseholdView, MismatchView, SignInView, UnencryptedView } from "./screens/sign-in";
import { WhoView } from "./screens/who";
import { Shell } from "./shell";

export function App() {
  const model = useModel();
  useEffect(() => {
    model.start().catch((e) => model.fail("launch", e));
  }, [model]);
  const phase = model.phase;
  switch (phase.kind) {
    case "starting":
      return null;
    case "server":
      return <SignInView />;
    case "unencrypted":
      return <UnencryptedView found={phase.found} />;
    case "sign-in":
      return <SignInView found={phase.found} key={phase.found.base} />;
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
