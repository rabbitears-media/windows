import { useCallback, useSyncExternalStore } from "react";
import type { PlayerController } from "./controller";

/** The player's position, redrawn as it moves on only while on; it is read afresh on every draw. */
export function usePosition(c: PlayerController, on: boolean): number {
  const subscribe = useCallback(
    (tick: () => void) => (on ? c.onPosition(tick) : () => {}),
    [c, on],
  );
  return useSyncExternalStore(subscribe, () => c.positionMs);
}
