// A Movies or TV tab: the profile's titles as a grid of posters under the
// Unwatched filter, the count and Sort.
import {
  clearLastFocusedChild,
  setFocus,
  type NextFocusResolver,
} from "@noriginmedia/norigin-spatial-navigation";
import { TRY_AGAIN } from "@rabbit-ears/core/copy";
import { memo, useCallback, useEffect, useMemo, useState } from "react";
import {
  SORTS,
  caption,
  choices,
  grid,
  loadTitles,
  patch,
  reread,
  type ItemKind,
  type Sort,
  type Title,
} from "../../shared/app/library";
import { useChanges } from "../../shared/ui/shown";
import { Button, FocusGroup } from "../focus";
import { Icon } from "../icon";
import { useModel } from "../../shared/ui/model-context";
import { useCommand, type Params } from "../nav";
import { useReady } from "../../shared/ui/ready";
import { PlayKeyScope, Tile, useOpen, usePlay } from "../tiles";
import "../browse.css";

// Six to a line: six tiles and the gaps between them fill the width between the gutters.
const TILE = 254;
const SORT_BUTTON = "library-sort";

export function LibraryScreen({ params }: { params: Params }) {
  const model = useModel();
  const kind: ItemKind = params.library === "tv" ? "show" : "movie";
  const page = `library-${kind}`;
  const kept = choices(model.profile!.id, kind);
  const [titles, setTitles] = useState<Title[]>();
  const [failed, setFailed] = useState(false);
  const [sort, setSort] = useState(kept.sort);
  const [reversed, setReversed] = useState(kept.reversed);
  const [unwatched, setUnwatched] = useState(kept.filters.unwatched);
  const [menu, setMenu] = useState(false);
  const load = useCallback(
    () =>
      loadTitles(model.viewer, kind)
        .then((t) => {
          setTitles(t);
          setFailed(false);
        })
        .catch((e) => {
          model.fail("library.load", e);
          setFailed(true);
        }),
    [model, kind],
  );
  useEffect(() => {
    load();
  }, [load]);
  useChanges((changes) => {
    if (!titles) return;
    reread(model.viewer, titles, changes)
      .then((fresh) => setTitles((all) => all && patch(all, fresh)))
      .catch((e) => model.fail("library.reread", e));
  });
  useEffect(() => {
    Object.assign(kept, { sort, reversed, filters: { unwatched } });
  }, [kept, sort, reversed, unwatched]);
  const gridKey = `${page}-grid`;
  // The grid is entered at its first tile after a sort or filter, as when first shown.
  useEffect(() => clearLastFocusedChild(gridKey), [gridKey, sort, reversed, unwatched]);
  const shown = useMemo(
    () => titles && grid(titles, { unwatched }, sort, reversed),
    [titles, unwatched, sort, reversed],
  );
  useReady(titles && `library ${params.library}`);
  const closeMenu = () => {
    setMenu(false);
    setFocus(SORT_BUTTON);
  };
  return (
    <div className="page browse">
      <PlayKeyScope>
        <FocusGroup focusKey={page}>
          <FocusGroup className="library-bar">
            <Button
              title="Unwatched"
              className={unwatched ? "on" : undefined}
              label={`Unwatched: ${unwatched ? "On" : "Off"}`}
              onPress={() => setUnwatched(!unwatched)}
            />
            <div className="caption">
              {titles && shown ? caption(kind, titles.length, shown.length, unwatched) : ""}
            </div>
            <div style={{ position: "relative" }}>
              <Button
                focusKey={SORT_BUTTON}
                label={`Sort: ${SORTS.find((s) => s.key === sort)!.title}`}
                onPress={() => setMenu(!menu)}
              >
                <Icon name="arrow-up-down" />
                <span className="faint">Sort:</span>
                <span>{SORTS.find((s) => s.key === sort)!.title}</span>
                <Icon name="chevron-down" />
              </Button>
              {menu && (
                <SortMenu
                  sort={sort}
                  reversed={reversed}
                  close={closeMenu}
                  pick={(s) => {
                    // A sort other than the current one starts in its default direction.
                    if (s !== sort) {
                      setSort(s);
                      setReversed(false);
                    }
                    closeMenu();
                  }}
                  reverse={() => {
                    setReversed(!reversed);
                    closeMenu();
                  }}
                />
              )}
            </div>
          </FocusGroup>
          {!shown ? (
            failed ? (
              <>
                <div className="message">Your library isn’t available right now.</div>
                <FocusGroup className="message-row">
                  <Button title={TRY_AGAIN} onPress={load} />
                </FocusGroup>
              </>
            ) : (
              <div className="message">Loading…</div>
            )
          ) : shown.length === 0 ? (
            <div className="message">
              {kind === "movie" ? "No movies match." : "No shows match."}
            </div>
          ) : (
            <FocusGroup className="grid" focusKey={gridKey} nextFocusResolver={byIndex}>
              {shown.map((t) => (
                <GridTile key={t.id} t={t} />
              ))}
            </FocusGroup>
          )}
        </FocusGroup>
      </PlayKeyScope>
    </div>
  );
}

/** Drawn again only when its title changes, so a sort or the sort menu leaves the tiles be. */
const GridTile = memo(function GridTile({ t }: { t: Title }) {
  const play = usePlay();
  const open = useOpen();
  return (
    <Tile
      width={TILE}
      title={t.title}
      line={t.line}
      art={t.poster}
      step={t.step}
      progress={t.progress}
      onPlayKey={play.title(t)}
      onPress={() => open(t)}
    />
  );
});

// As browse.css lays out .grid.
const COLUMNS = 6;

/** The D-pad's move through the grid by index, its tiles being in DOM order: a press measures no other tile. */
const byIndex: NextFocusResolver = (direction, focusKey, siblings) => {
  const from = siblings.find((s) => s.focusKey === focusKey)?.node;
  const tiles = [...(from?.parentElement?.children ?? [])];
  const i = tiles.indexOf(from!);
  const row = (j: number) => Math.floor(j / COLUMNS);
  const below = Math.min(i + COLUMNS, tiles.length - 1);
  const to = {
    left: i % COLUMNS ? i - 1 : -1,
    right: (i + 1) % COLUMNS ? i + 1 : -1,
    up: i - COLUMNS,
    // The nearest tile in the row below, which may be short.
    down: row(below) > row(i) ? below : -1,
  }[direction];
  return siblings.find((s) => s.node === tiles[to]) ?? null;
};

function SortMenu(p: {
  sort: Sort;
  reversed: boolean;
  pick: (s: Sort) => void;
  reverse: () => void;
  close: () => void;
}) {
  useCommand("back", () => p.close());
  return (
    <FocusGroup className="menu" boundary>
      {SORTS.map((s) => (
        <Button
          key={s.key}
          label={s.title}
          autoFocus={s.key === p.sort}
          onPress={() => p.pick(s.key)}
        >
          <span>{s.title}</span>
          {s.key === p.sort && (
            <span className="chosen">
              <Icon name="check" />
            </span>
          )}
        </Button>
      ))}
      <Button label="Reverse order" onPress={p.reverse}>
        <span>Reverse order</span>
        {p.reversed && (
          <span className="chosen">
            <Icon name="check" />
          </span>
        )}
      </Button>
    </FocusGroup>
  );
}
