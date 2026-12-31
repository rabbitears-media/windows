import type { Schemas } from "@rabbit-ears/core";
import { useState } from "react";
import { Button, FocusGroup } from "../focus";
import { householdChoiceLabel } from "../../shared/app/household-choice";
import { useModel } from "../../shared/ui/model-context";
import { useCommand } from "../nav";
import { useReady } from "../../shared/ui/ready";
import { Page } from "./page";

/** An adult in several households: which one this Xbox joins. */
export function HouseholdScreen({ households }: { households: Schemas["HouseholdChoice"][] }) {
  const model = useModel();
  const [error, setError] = useState<string>();
  useReady("household");
  useCommand("back", () => {
    model.signOut();
  });
  return (
    <Page title="Which household is this Xbox in?" error={error}>
      <p>Its profiles show on Who’s watching.</p>
      <FocusGroup className="row" autoFocus>
        {households.map((h, i) => (
          <Button
            key={h.id}
            title={householdChoiceLabel(h.name, i)}
            onPress={() =>
              model
                .chooseHousehold(h)
                .catch((e) => setError(e instanceof Error ? e.message : String(e)))
            }
          />
        ))}
      </FocusGroup>
    </Page>
  );
}
