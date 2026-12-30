// Marks each screen's content as in place, for the screenshot run to wait on:
// `data-ready` on the root names what the screen shown shows.
import { useEffect } from "react";
import { useShown } from "./shown";

export function useReady(marker: string | false | undefined) {
  const shown = useShown();
  useEffect(() => {
    if (!marker || !shown) return;
    document.documentElement.dataset.ready = marker;
    return () => {
      if (document.documentElement.dataset.ready === marker)
        delete document.documentElement.dataset.ready;
    };
  }, [marker, shown]);
}
