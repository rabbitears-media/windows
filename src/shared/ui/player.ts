// What the Xbox and desktop players share beyond their markup and keys: the
// controller's options from the route, the controls' idle time from when the
// picture starts, and Up next's Autoplay switch and countdown.
import { setAutoplay as saveAutoplay } from "@rabbit-ears/core/data";
import { useEffect, useState, useSyncExternalStore } from "react";
import type { AppModel } from "../app/model";
import { deviceSnapshot, hlsLibrarySupported, watchDevice } from "../player/capabilities";
import type { ControllerOptions, PlayerController } from "../player/controller";

/** How long Up next counts down before it plays, with the profile's autoplay on. */
export const COUNTDOWN_S = 10;

const startAt = (p: string | undefined) => {
  const n = p === undefined ? NaN : Number(p);
  return Number.isFinite(n) && n >= 0 ? n : undefined;
};

/** The player's options for the play a route's params name, for the active profile. */
export function controllerOptions(
  model: AppModel,
  params: Record<string, string>,
  xbox: boolean,
): ControllerOptions {
  return {
    api: model.api,
    base: model.base!,
    profileId: model.profile!.id,
    itemId: params.id,
    positionMs: startAt(params.positionMs),
    editionId: params.edition,
    audioTrackId: params.audio,
    playlistId: params.playlist,
    index: startAt(params.index),
    collectionId: params.collection,
    snapshot: () => deviceSnapshot(model.base!),
    watchGroups: (onChange) => watchDevice(model.base!, onChange),
    // Through the device's fetch, which reaches the server whatever its CORS answers.
    fetchText: async (url) => {
      const r = await model.fetch(new Request(url));
      if (!r.ok) throw new Error(`Subtitles answered ${r.status}`);
      return r.text();
    },
    report: (context, e, message) => model.fail(context, e, message),
    loadHls: () => import("hls.js").then((m) => m.default),
    hlsViaLibrary: hlsLibrarySupported,
    xbox,
    askNext: !params.alone,
    skipModes: () => model.profile ?? {},
    audioLanguage: () => model.profile?.audioLanguage,
    played: (title) => model.announce(title),
    onMoved: (moved) =>
      model.onChange((changes) => changes.forEach((c) => c.moved && moved(c.moved))),
    // A batch that names nothing may follow a time out of view or a resync, whose ends went unheard.
    onEnded: (ended) =>
      model.onChange((changes) =>
        changes.length ? changes.forEach((c) => c.ended && ended(c.ended)) : ended(),
      ),
  };
}

/** Whether the picture has started moving, calling started each time it does. */
export function useRolling(c: PlayerController, started: () => void): boolean {
  const rolling = c.rolling;
  useEffect(() => {
    if (rolling) started();
  }, [rolling, started]);
  return rolling;
}

/** The profile's autoplay, and its switch, which saves it for every device and the next player. */
export function useAutoplay(model: AppModel): [boolean, (on: boolean) => void] {
  const kept = useSyncExternalStore(
    (l) => model.subscribe(l),
    () => model.profile?.autoplay !== false,
  );
  // A pick not yet saved, or whose save failed, holds while the profile's stays what it was then.
  const [pick, setPick] = useState<{ on: boolean; over: boolean }>();
  const turn = (on: boolean) => {
    setPick({ on, over: kept });
    saveAutoplay(model.viewer, on)
      .then((saved) => {
        if (model.profile) model.profile.autoplay = saved;
        setPick(undefined);
      })
      .catch((e) => model.fail("player.autoplay", e, "Couldn’t save Autoplay."));
  };
  return [pick && pick.over === kept ? pick.on : kept, turn];
}

/**
 * The seconds left before Up next plays, counting down only while autoplay is on; play is called
 * once they run out, and restart counts from the top again. With holdHidden they stand still while
 * the page is hidden.
 */
export function useCountdown(
  autoplay: boolean,
  play: () => void,
  holdHidden = false,
): [number, () => void] {
  const [left, setLeft] = useState(COUNTDOWN_S);
  useEffect(() => {
    if (!autoplay) return;
    const t = setInterval(() => {
      if (!(holdHidden && document.visibilityState === "hidden")) setLeft((n) => n - 1);
    }, 1000);
    return () => clearInterval(t);
  }, [autoplay, holdHidden]);
  useEffect(() => {
    if (autoplay && left <= 0) play();
  }, [autoplay, left, play]);
  return [Math.max(0, left), () => setLeft(COUNTDOWN_S)];
}
