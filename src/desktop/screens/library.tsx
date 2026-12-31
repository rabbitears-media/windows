// A Movies or TV page, as the Mac's grid: the Unwatched filter, the count and
// the sort over a grid of posters.
import { ArrowDown, ArrowUp, Square, SquareCheck } from "lucide-static";
import { useEffect, useMemo, useState } from "react";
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
} from "../../shared/app/library";
import { useModel } from "../../shared/ui/model-context";
import { useLoad } from "../../shared/ui/load";
import { useReady } from "../../shared/ui/ready";
import { useRows } from "../../shared/ui/rows";
import { useChanges } from "../../shared/ui/shown";
import type { Params } from "../routes";
import { Card, Message, Svg, useOpen, usePlay } from "../ui";

export function LibraryPage({ params }: { params: Params }) {
  const model = useModel();
  const kind: ItemKind = params.library === "tv" ? "show" : "movie";
  const {
    value: titles,
    failed,
    reload,
    refresh,
  } = useLoad("library.load", () => loadTitles(model.viewer, kind, (c, e) => model.fail(c, e)));
  useEffect(() => reload(), [reload]);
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
  // Kept per profile and tab for as long as the app runs.
  const kept = choices(model.profile!.id, kind);
  const [sort, setSort] = useState<Sort>(kept.sort);
  const [reversed, setReversed] = useState(kept.reversed);
  const [unwatched, setUnwatched] = useState(kept.filters.unwatched);
  useEffect(() => {
    Object.assign(kept, { sort, reversed, filters: { unwatched } });
  }, [kept, sort, reversed, unwatched]);
  const open = useOpen();
  const play = usePlay();
  const shown = useMemo(
    () => (titles ? grid(titles, { unwatched }, sort, reversed) : []),
    [titles, unwatched, sort, reversed],
  );
  const { ref, span } = useRows(shown.length);
  useReady(titles && `library ${kind}`);
  return (
    <div className="page library">
      <div className="list-bar">
        <button
          className={"check" + (unwatched ? " on" : "")}
          aria-pressed={unwatched}
          onClick={() => setUnwatched(!unwatched)}
        >
          <Svg svg={unwatched ? SquareCheck : Square} size={15} />
          Unwatched
        </button>
        {titles ? (
          <span className="caption">{caption(kind, titles.length, shown.length, unwatched)}</span>
        ) : null}
        <span className="spacer" />
        <label className="sort">
          <span>Sort</span>
          <select
            aria-label="Sort by"
            value={sort}
            onChange={(e) => {
              // A new sort starts in its default direction.
              setReversed(false);
              setSort(e.target.value as Sort);
            }}
          >
            {SORTS.map((s) => (
              <option key={s.key} value={s.key}>
                {s.title}
              </option>
            ))}
          </select>
        </label>
        <button
          className="icon-button"
          aria-label={reversed ? "Reversed order" : "Default order"}
          aria-pressed={reversed}
          title="Reverse the order"
          onClick={() => setReversed(!reversed)}
        >
          <Svg svg={reversed ? ArrowUp : ArrowDown} size={16} />
        </button>
      </div>
      {!titles ? (
        failed ? (
          <Message text="This library isn’t available right now." retry={reload} />
        ) : (
          <Message text="Loading…" />
        )
      ) : !shown.length ? (
        <Message text={kind === "movie" ? "No movies match." : "No shows match."} />
      ) : (
        <div
          className="grid"
          ref={ref}
          style={{ paddingTop: span.before, paddingBottom: span.after }}
        >
          {shown.slice(span.from, span.to).map((t) => (
            <Card
              key={t.id}
              title={t.title}
              // A line even when empty keeps every row as tall, as useRows counts on.
              line={t.line || "\u00a0"}
              art={t.poster}
              step={t.step}
              progress={t.progress}
              onOpen={() => open(t)}
              onPlay={play.title(t)}
            />
          ))}
        </div>
      )}
    </div>
  );
}
