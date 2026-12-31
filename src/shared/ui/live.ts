// Live updates: while a profile browses and the page is in view, core's
// follower holds a poll of the server's events, and each batch reaches the
// screens through the model's announce as the titles it names. A library's
// scan and a resync have them read all they show again. A household event and
// a resync have the model read the household's profiles again. Coming back into
// view follows on from the cursor, so what happened while hidden is heard then.
import { ok } from "@rabbit-ears/core";
import { follow, type LiveEvent, type Visibility } from "@rabbit-ears/core/live";
import { useEffect } from "react";
import type { AppModel, Change } from "../app/model";
import { useModel } from "./model-context";

const page: Visibility = {
  hidden: () => document.visibilityState === "hidden",
  subscribe: (changed) => {
    document.addEventListener("visibilitychange", changed);
    return () => document.removeEventListener("visibilitychange", changed);
  },
};

/**
 * The title a watch event names, or the playlist or collection whose progress
 * moved. A play's start writes no watch state; its end or move tells where a
 * position that played on stopped.
 */
function changed(e: LiveEvent): Change[] {
  if (e.kind === "playback" && e.change === "moved" && e.itemId)
    return [{ id: e.itemId, moved: e.sessionId }];
  if (e.kind === "playback" && e.change === "ended" && e.itemId)
    return [{ id: e.itemId, ended: e.sessionId }];
  const id =
    e.kind === "progress"
      ? (e.playlistId ?? e.collectionId)
      : e.kind === "watch_state"
        ? e.itemId
        : undefined;
  return id ? [{ id }] : [];
}

function heard(model: AppModel, events: LiveEvent[]) {
  if (!events.length || events.some((e) => e.kind === "household")) void model.rereadMe("live.me");
  let changes = events.flatMap(changed);
  if (!events.length || events.some((e) => e.kind === "library")) {
    model.announce();
    // Read again with everything else; a move or an end still reaches its player.
    changes = changes.filter((c) => c.moved || c.ended);
  }
  if (changes.length) model.announce(...changes);
}

/** Follows the server's events while mounted, as the Shell is while a profile browses. */
export function useLive() {
  const model = useModel();
  useEffect(
    () =>
      follow(model.api, {
        onEvents: (events) => heard(model, events),
        visibility: page,
        // The stream's 401 may be a proxy's: only Me's, the server's own, signs out.
        signedOut: () =>
          void ok(model.api.GET("/me")).catch((e) => model.fail("live.signed-out", e)),
      }),
    [model],
  );
}
