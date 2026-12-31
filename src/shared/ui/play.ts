// Playing or opening a title from a tile or a page, by the app's own
// navigation.
import type { Item } from "@rabbit-ears/core/data";
import { playParams, titlePlay, type PlayRequest } from "../app/play-key";
import { useModel } from "./model-context";

interface Nav {
  push(route: string, params?: Record<string, string>): void;
}

/**
 * Plays a request, or what a title's Play plays, a failure reported under
 * context; `alone`, as Search plays, lets nothing follow it.
 */
export function usePlayOn(nav: Nav, context: string, alone?: boolean) {
  const model = useModel();
  const request = (r: PlayRequest) => nav.push("player", playParams(r, alone));
  return {
    request,
    title: (item: Pick<Item, "id" | "kind">) => () => {
      titlePlay(model.viewer, item)
        .then((r) => r && request(r))
        .catch((e) => model.fail(context, e, "Couldn’t play it."));
    },
  };
}

/** Opens a title's page: a season's own, else its details. */
export const opener = (nav: Nav) => (item: Pick<Item, "id" | "kind">) =>
  nav.push(item.kind === "season" ? "season" : "detail", { id: item.id });
