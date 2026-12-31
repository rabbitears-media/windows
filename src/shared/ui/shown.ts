// Which screen shows, and the changes a screen applies: a screen kept under
// another does nothing while hidden and catches up once it shows again.
import { createContext, useContext, useEffect, useLayoutEffect, useRef } from "react";
import type { Change } from "../app/model";
import { useModel } from "./model-context";

/** Whether the calling screen shows; false under a screen pushed over it. */
export const ShownContext = createContext(true);

export const useShown = () => useContext(ShownContext);

/** The longest a screen shown goes between two whole reads for changes that may be any show's, as web's. */
export const AGGREGATE_MS = 60_000;

interface Held {
  apply: (changes: Change[]) => void;
  shown: boolean;
  anyShow?: (change: Change) => boolean;
  /** None while nothing waits; empty once anything may have changed. */
  pending?: Change[];
  /** When the screen last read all it shows: as it mounted, or for an empty batch or a change that may be any show's. */
  read: number;
  /** Changes that may be any show's, waiting for the minute since read to end. */
  later?: Change[];
  timer?: ReturnType<typeof setTimeout>;
}

function flush(h: Held) {
  if (!h.shown || !h.pending) return;
  const changes = h.pending;
  h.pending = undefined;
  if (!changes.length || (h.anyShow && changes.some(h.anyShow))) h.read = Date.now();
  h.apply(changes);
}

function hold(h: Held, changes: Change[]) {
  h.pending = h.pending?.length === 0 || !changes.length ? [] : [...(h.pending ?? []), ...changes];
}

/** The changes waiting for their minute, no longer waiting. */
function take(h: Held) {
  clearTimeout(h.timer);
  const waiting = h.later ?? [];
  h.later = h.timer = undefined;
  return waiting;
}

function hear(h: Held, changes: Change[]) {
  const wait = h.read + AGGREGATE_MS - Date.now();
  // An empty batch reads all that waits; a read due reads it too.
  if (!changes.length) take(h);
  else if (wait <= 0) changes = [...take(h), ...changes];
  const later = changes.length && h.shown && wait > 0 && h.anyShow ? changes.filter(h.anyShow) : [];
  if (later.length) {
    h.later = [...(h.later ?? []), ...later];
    h.timer ??= setTimeout(() => (hold(h, take(h)), flush(h)), wait);
  }
  const now = changes.filter((c) => !later.includes(c));
  if (now.length || !changes.length) hold(h, now);
  flush(h);
}

/**
 * Calls apply with the changes the app announces: at once while the calling
 * screen shows, else together once it shows again. Empty, they say anything
 * shown may have changed. A change anyShow says may be any show's, read by
 * reading every show again, reaches apply at most once a minute while the
 * screen shows, the last of those held at the minute's end.
 */
export function useChanges(
  apply: (changes: Change[]) => void,
  anyShow?: (change: Change) => boolean,
) {
  const model = useModel();
  const shown = useShown();
  const held = useRef<Held>({ apply, shown, read: 0 });
  useLayoutEffect(() => {
    Object.assign(held.current, { apply, shown, anyShow });
    flush(held.current);
  });
  useEffect(() => {
    const h = held.current;
    h.read = Date.now();
    const stop = model.onChange((changes) => hear(h, changes));
    return () => {
      stop();
      take(h);
    };
  }, [model]);
}
