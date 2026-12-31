// Search: a field and, under it, a row of tiles for each kind of match the
// server finds, kept when a result is opened and the tab comes back. A opens
// the field for the console's keyboard; the Play key plays a match alone.
import { SEARCH_DEBOUNCE_MS } from "@rabbit-ears/core/copy";
import { useEffect, useState } from "react";
import {
  SECTIONS,
  UNAVAILABLE,
  anyShow,
  keepSearch,
  keptSearch,
  queryOf,
  search,
  touches,
  type Hit,
  type Hits,
} from "../../shared/app/search";
import { useChanges } from "../../shared/ui/shown";
import { Field, FocusGroup } from "../focus";
import { Icon } from "../icon";
import { useModel } from "../../shared/ui/model-context";
import type { Params } from "../nav";
import { useReady } from "../../shared/ui/ready";
import { PlayKeyScope, Tile, useOpen, usePlay } from "../tiles";
import "../browse.css";

const PAGE = "search-page";
export const SEARCH_FIELD = "search-field";

interface Answer {
  q: string;
  hits?: Hits;
  error?: string;
}

export function SearchScreen(_: { params: Params }) {
  const model = useModel();
  const profileId = model.profile!.id;
  const [text, setText] = useState(() => keptSearch(profileId)?.query ?? "");
  const [answer, setAnswer] = useState<Answer | undefined>(() => {
    const k = keptSearch(profileId);
    return k?.hits ? { q: queryOf(k.query), hits: k.hits } : undefined;
  });
  // Asked again once something it may show is marked or played.
  const [round, setRound] = useState(0);
  const q = queryOf(text);
  const known = answer?.q === q ? answer.hits : undefined;
  useChanges(
    (changes) => {
      if (touches(known, changes)) setRound((r) => r + 1);
    },
    (c) => anyShow(known, c),
  );
  // A kept answer shows at once and is asked again on mount, as the tab is unmounted while away.
  useEffect(() => {
    if (!q) return;
    let live = true;
    const timer = setTimeout(() => {
      search(model.viewer, q, (c, e) => model.fail(c, e))
        .then((hits) => {
          if (!live) return;
          setAnswer({ q, hits });
          keepSearch(profileId, q, hits);
        })
        .catch((e) => {
          model.fail("search.run", e);
          if (live) setAnswer({ q, error: UNAVAILABLE });
        });
    }, SEARCH_DEBOUNCE_MS);
    return () => {
      live = false;
      clearTimeout(timer);
    };
  }, [q, round, model, profileId]);
  const shown = q && answer?.q === q ? answer : undefined;
  const sections = SECTIONS.filter((s) => shown?.hits?.[s.key]?.length);
  useReady(q ? !!shown && `search ${q}` : "search");
  return (
    <div className="page browse">
      <PlayKeyScope>
        <FocusGroup focusKey={PAGE}>
          <div className="search-box">
            <Icon name="search" size={48} />
            <Field
              label="Search"
              focusKey={SEARCH_FIELD}
              placeholder="Movies and shows"
              value={text}
              onChange={(t) => {
                setText(t);
                keepSearch(profileId, t, answer?.q === queryOf(t) ? answer.hits : undefined);
              }}
            />
          </div>
          {shown?.error ? <div className="message">{shown.error}</div> : null}
          {q && !shown ? <div className="message">Searching…</div> : null}
          {shown?.hits && !sections.length ? (
            <div className="message">{`Nothing matches “${q}”.`}</div>
          ) : null}
          {sections.map((s) => (
            <Row key={s.key} title={s.title} hits={shown!.hits![s.key]!} />
          ))}
        </FocusGroup>
      </PlayKeyScope>
    </div>
  );
}

function Row({ title, hits }: { title: string; hits: Hit[] }) {
  const play = usePlay(true);
  const open = useOpen();
  return (
    <FocusGroup className="strip">
      <div className="search-heading">{title}</div>
      <div className="strip-list">
        {hits.map((h) => (
          <Tile
            key={h.id}
            title={h.title}
            line={h.line}
            art={h.art}
            step={h.step}
            progress={h.progress}
            onPlayKey={play.title(h)}
            onPress={() => open(h)}
          />
        ))}
      </div>
    </FocusGroup>
  );
}
