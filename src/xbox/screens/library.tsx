// A Movies or TV tab: the profile's titles as a grid of posters under the
// Unwatched filter, the count and Sort.
import {
  clearLastFocusedChild,
  setFocus,
  type NextFocusResolver,
} from "@noriginmedia/norigin-spatial-navigation";
import {
  memo,
  useEffect,
  useId,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
} from "react";
import {
  SORTS,
  anyShow,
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
import { useRows } from "../../shared/ui/rows";
import { useChanges, useShown } from "../../shared/ui/shown";
import { Button, FocusGroup } from "../focus";
import { Icon } from "../icon";
import { ChoiceMenu, MenuRow } from "../menu";
import { useLoad } from "../../shared/ui/load";
import { useModel } from "../../shared/ui/model-context";
import type { Params } from "../nav";
import { useReady } from "../../shared/ui/ready";
import { Failed, PlayKeyScope, Tile, useOpen, usePlay } from "../tiles";
import "../browse.css";

// Six to a line: six tiles and the gaps between them fill the width between the gutters.
const TILE = 254;

export function LibraryScreen({ params }: { params: Params }) {
  const model = useModel();
  const kind: ItemKind = params.library === "tv" ? "show" : "movie";
  const page = `library-${kind}`;
  const kept = choices(model.profile!.id, kind);
  const {
    value: titles,
    failed,
    reload,
    refresh,
  } = useLoad("library.load", () => loadTitles(model.viewer, kind, (c, e) => model.fail(c, e)));
  useEffect(() => reload(), [reload]);
  const [sort, setSort] = useState(kept.sort);
  const [reversed, setReversed] = useState(kept.reversed);
  const [unwatched, setUnwatched] = useState(kept.filters.unwatched);
  const [menu, setMenu] = useState(false);
  const sortKey = useId();
  useChanges(
    (changes) => {
      if (!titles) return;
      if (!changes.length) return void reload();
      refresh(reread(model.viewer, titles, changes), patch).catch((e) =>
        model.fail("library.reread", e),
      );
    },
    (c) => !!titles && anyShow(titles, c),
  );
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
  // A tab hidden loses its scroll, and the window with it, so the tile focused would go undrawn.
  const visible = useShown();
  const scroller = useRef<HTMLDivElement>(null);
  const scrolled = useRef(0);
  useLayoutEffect(() => {
    if (visible && scroller.current) scroller.current.scrollTop = scrolled.current;
  }, [visible]);
  const { ref, span, reveal } = useRows(shown?.length ?? 0);
  // The tile the D-pad is moving to while it is yet undrawn.
  const want = useRef<number>(undefined);
  useEffect(() => {
    const at = want.current;
    if (at === undefined) return;
    const t = shown?.[at];
    if (t && (at < span.from || at >= span.to)) return;
    want.current = undefined;
    if (t) setFocus(tileKey(page, t));
  }, [span, shown, page]);
  const byIndex: NextFocusResolver = (direction, focusKey, siblings) => {
    const i = shown!.findIndex((t) => tileKey(page, t) === focusKey);
    const row = (j: number) => Math.floor(j / COLUMNS);
    const below = Math.min(i + COLUMNS, shown!.length - 1);
    const to = {
      left: i % COLUMNS ? i - 1 : -1,
      right: (i + 1) % COLUMNS && i + 1 < shown!.length ? i + 1 : -1,
      up: i - COLUMNS,
      // The nearest tile in the row below, which may be short.
      down: row(below) > row(i) ? below : -1,
    }[direction];
    if (i < 0 || to < 0) return null;
    const next = siblings.find((s) => s.focusKey === tileKey(page, shown![to]));
    if (next) return next;
    // Held where it is while the tile is drawn, and focused then.
    want.current = to;
    reveal(to);
    return siblings.find((s) => s.focusKey === focusKey) ?? null;
  };
  useReady(titles && `library ${params.library}`);
  const closeMenu = () => {
    setMenu(false);
    setFocus(sortKey);
  };
  return (
    <div
      className="page browse"
      ref={scroller}
      onScroll={(e) => visible && (scrolled.current = e.currentTarget.scrollTop)}
    >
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
                focusKey={sortKey}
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
              <Failed text="Your library isn’t available right now." retry={reload} />
            ) : (
              <div className="message">Loading…</div>
            )
          ) : shown.length === 0 ? (
            <div className="message">
              {kind === "movie" ? "No movies match." : "No shows match."}
            </div>
          ) : (
            <FocusGroup focusKey={gridKey} nextFocusResolver={byIndex}>
              <div
                className="grid"
                ref={ref}
                style={
                  {
                    "--before": `${span.before}px`,
                    "--after": `${span.after}px`,
                  } as CSSProperties
                }
              >
                {shown.slice(span.from, span.to).map((t) => (
                  <GridTile key={t.id} t={t} focusKey={tileKey(page, t)} />
                ))}
              </div>
            </FocusGroup>
          )}
        </FocusGroup>
      </PlayKeyScope>
    </div>
  );
}

/** Drawn again only when its title changes, so a sort or the sort menu leaves the tiles be. */
const GridTile = memo(function GridTile({ t, focusKey }: { t: Title; focusKey: string }) {
  const play = usePlay();
  const open = useOpen();
  return (
    <Tile
      width={TILE}
      focusKey={focusKey}
      title={t.title}
      // A line even when empty keeps every row as tall, as useRows counts on.
      line={t.line || "\u00a0"}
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

const tileKey = (page: string, t: Title) => `${page}-${t.id}`;

function SortMenu(p: {
  sort: Sort;
  reversed: boolean;
  pick: (s: Sort) => void;
  reverse: () => void;
  close: () => void;
}) {
  return (
    <ChoiceMenu
      value={p.sort}
      options={SORTS.map((s) => ({ key: s.key, title: s.title }))}
      pick={(key) => p.pick(key as Sort)}
      close={p.close}
    >
      <MenuRow title="Reverse order" checked={p.reversed} onPress={p.reverse} />
    </ChoiceMenu>
  );
}
