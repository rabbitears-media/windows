// Which screen shows, and the changes a screen applies: a screen kept under
// another does nothing while hidden and catches up once it shows again.
import { createContext, useContext, useEffect, useLayoutEffect, useRef } from "react";
import type { Change } from "../app/model";
import { useModel } from "./model-context";

/** Whether the calling screen shows; false under a screen pushed over it. */
export const ShownContext = createContext(true);

export const useShown = () => useContext(ShownContext);

interface Held {
  apply: (changes: Change[]) => void;
  shown: boolean;
  /** None while nothing waits; empty once anything may have changed. */
  pending?: Change[];
}

function flush(h: Held) {
  if (!h.shown || !h.pending) return;
  const changes = h.pending;
  h.pending = undefined;
  h.apply(changes);
}

/**
 * Calls apply with the changes the app announces: at once while the calling
 * screen shows, else together once it shows again. Empty, they say anything
 * shown may have changed.
 */
export function useChanges(apply: (changes: Change[]) => void) {
  const model = useModel();
  const shown = useShown();
  const held = useRef<Held>({ apply, shown });
  useLayoutEffect(() => {
    held.current.apply = apply;
    held.current.shown = shown;
    flush(held.current);
  });
  useEffect(
    () =>
      model.onChange((changes) => {
        const h = held.current;
        h.pending =
          h.pending?.length === 0 || !changes.length ? [] : [...(h.pending ?? []), ...changes];
        flush(h);
      }),
    [model],
  );
}
