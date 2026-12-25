// Marks each screen's content as in place, for the screenshot run to wait on:
// `data-ready` on the root names what the newest screen shows.
import { useEffect } from "react";

export function useReady(marker: string | false | undefined) {
  useEffect(() => {
    if (!marker) return;
    document.documentElement.dataset.ready = marker;
    return () => {
      if (document.documentElement.dataset.ready === marker)
        delete document.documentElement.dataset.ready;
    };
  }, [marker]);
}
