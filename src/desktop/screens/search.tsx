// Search, as the Mac's: the toolbar's text, asked a moment after typing
// stops, and a grid of cards for each section that found anything. A result
// plays alone, with nothing after it.
import { SEARCH_DEBOUNCE_MS } from "@rabbit-ears/core/copy";
import { useEffect, useState } from "react";
import {
  SECTIONS,
  UNAVAILABLE,
  anyShow,
  queryOf,
  search,
  touches,
  type Hits,
} from "../../shared/app/search";
import { useModel } from "../../shared/ui/model-context";
import { useReady } from "../../shared/ui/ready";
import { useChanges } from "../../shared/ui/shown";
import { usePageTitle } from "../nav";
import type { Params } from "../routes";
import { Card, Message, useOpen, usePlay } from "../ui";

export function SearchPage({ params }: { params: Params }) {
  const model = useModel();
  const q = queryOf(params.q ?? "");
  const [found, setFound] = useState<{ q: string; hits?: Hits }>();
  // Asked again once something it may show is marked or played.
  const [round, setRound] = useState(0);
  const known = found?.q === q ? found.hits : undefined;
  useChanges(
    (changes) => {
      if (touches(known, changes)) setRound((r) => r + 1);
    },
    (c) => anyShow(known, c),
  );
  usePageTitle("Search");
  useEffect(() => {
    if (!q) return;
    let live = true;
    const wait = setTimeout(() => {
      search(model.viewer, q, (c, e) => model.fail(c, e))
        .then((hits) => live && setFound({ q, hits }))
        .catch((e) => {
          model.fail("search", e);
          if (live) setFound({ q });
        });
    }, SEARCH_DEBOUNCE_MS);
    return () => {
      live = false;
      clearTimeout(wait);
    };
  }, [model, q, round]);
  const open = useOpen();
  const play = usePlay(true);
  const hits = found?.hits;
  useReady(found && "search");
  return (
    <div className="page search-page">
      {!found ? (
        q ? (
          <Message text="Loading…" />
        ) : null
      ) : !hits ? (
        <Message text={UNAVAILABLE} />
      ) : !Object.keys(hits).length ? (
        <Message text={`Nothing matches “${found.q}”.`} />
      ) : (
        SECTIONS.filter((s) => hits[s.key]).map((s) => (
          <section key={s.key} className="search-section" aria-label={s.title}>
            <h2>{s.title}</h2>
            <div className="grid">
              {hits[s.key]!.map((h) => (
                <Card
                  key={h.id}
                  title={h.title}
                  line={h.line}
                  art={h.art}
                  step={h.step}
                  progress={h.progress}
                  onOpen={() => open(h)}
                  onPlay={play.title(h)}
                />
              ))}
            </div>
          </section>
        ))
      )}
    </div>
  );
}
