// The app from launch: onboarding by the model's phase, then the shell.
import { useEffect } from "react";
import { useModel } from "../shared/ui/model-context";
import { useCommands } from "./nav";
import { SignInScreen } from "./screens/sign-in";
import { HouseholdScreen } from "./screens/household";
import { MismatchScreen, ServerScreen, UnencryptedScreen } from "./screens/server";
import { WhoScreen } from "./screens/who";
import { Shell } from "./shell";

export function App() {
  const model = useModel();
  useCommands();
  useEffect(() => {
    model.start().catch((e) => model.fail("launch", e));
  }, [model]);
  const phase = model.phase;
  switch (phase.kind) {
    case "starting":
      return (
        <div className="page browse">
          <div className="message">Loading…</div>
        </div>
      );
    case "server":
      return <ServerScreen />;
    case "unencrypted":
      return <UnencryptedScreen />;
    case "sign-in":
      return <SignInScreen key={phase.found.base} found={phase.found} />;
    case "household":
      return <HouseholdScreen households={phase.households} />;
    case "who":
      return <WhoScreen />;
    case "browsing":
      return <Shell key={model.profile?.id} />;
    case "mismatched":
      return <MismatchScreen />;
  }
}
