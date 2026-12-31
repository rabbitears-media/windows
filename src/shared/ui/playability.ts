// How this device would play a title now, as the server rates it from the device's facts.
import { ok, type Schemas } from "@rabbit-ears/core";
import { useEffect, useState } from "react";
import { deviceSnapshot } from "../player/capabilities";
import { useModel } from "./model-context";

/** The verdict for the title; none until the server says, or when it cannot, which is reported. */
export function usePlayability(itemId: string) {
  const model = useModel();
  const [verdict, setVerdict] = useState<Schemas["Verdict"]>();
  useEffect(() => {
    let live = true;
    deviceSnapshot(model.base!)
      .then((body) =>
        ok(model.api.POST("/items/{itemId}/playability", { params: { path: { itemId } }, body })),
      )
      .then((p) => live && setVerdict(p.verdict))
      .catch((e) => model.fail("detail.playability", e));
    return () => {
      live = false;
    };
  }, [model, itemId]);
  return verdict;
}
