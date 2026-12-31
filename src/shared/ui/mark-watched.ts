import { toggleWatched, type Detail } from "../app/detail";
import { useModel } from "./model-context";

/** Marks the page's title watched or unwatched, telling the screens once the server has it. */
export function useMarkWatched(d: Detail) {
  const model = useModel();
  return () =>
    toggleWatched(model.viewer, d)
      .then(() => model.announce({ id: d.item.id, showId: d.show?.id }))
      .catch((e) => model.fail("detail.watched", e, "Couldn’t save that."));
}
