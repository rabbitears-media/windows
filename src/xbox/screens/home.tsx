// Home: the server's rows for the profile. The first title in progress is the
// hero, with Resume and Details; the rest of Continue watching follows wide
// under Also in progress, then the other rows.
import { artKey } from "@rabbit-ears/core/artwork";
import { CONTINUE_WATCHING, TRY_AGAIN } from "@rabbit-ears/core/copy";
import { join } from "@rabbit-ears/core/format";
import { useCallback, useEffect, useRef, useState } from "react";
import {
  entryStep,
  entrySub,
  entryTitle,
  loadHome,
  progressing,
  rowName,
  tileTitle,
  type HomeEntry,
  type HomeRow,
  type Progressing,
} from "../../shared/app/home";
import { useChanges } from "../../shared/ui/shown";
import { Button, FocusGroup } from "../focus";
import { useModel } from "../../shared/ui/model-context";
import type { Params } from "../nav";
import { useReady } from "../../shared/ui/ready";
import {
  Art,
  Bar,
  PlayKeyScope,
  Tile,
  useFirstFocus,
  useOpen,
  usePlay,
  usePlayKey,
  type Shape,
} from "../tiles";
import "../browse.css";

const PAGE = "home-page";

export function HomeScreen(_: { params: Params }) {
  const model = useModel();
  const [rows, setRows] = useState<HomeRow[]>();
  const [failed, setFailed] = useState(false);
  const load = useCallback(
    () =>
      loadHome(model.viewer)
        .then((r) => {
          setRows(r);
          setFailed(false);
        })
        .catch((e) => {
          model.fail("home.load", e);
          setFailed(true);
        }),
    [model],
  );
  useEffect(() => {
    load();
  }, [load]);
  useChanges(load);
  // With no tile to take first focus, the tab bar takes it, else the D-pad reaches nothing.
  useFirstFocus(failed || rows?.length === 0 ? "tab-home" : undefined);
  useReady(rows && "home");
  return (
    <div className="page browse">
      <PlayKeyScope>
        <FocusGroup focusKey={PAGE}>
          {!rows ? (
            failed ? (
              <Failed retry={load} />
            ) : (
              <div className="message">Loading…</div>
            )
          ) : !rows.length ? (
            <div className="message">Nothing here yet.</div>
          ) : (
            rows.map((row, i) => (
              <Row key={`${row.kind}-${row.occasion?.id ?? i}`} row={row} first={i === 0} />
            ))
          )}
        </FocusGroup>
      </PlayKeyScope>
    </div>
  );
}

function Failed({ retry }: { retry: () => void }) {
  return (
    <>
      <div className="message">Home isn’t available right now.</div>
      <FocusGroup className="message-row">
        <Button title={TRY_AGAIN} onPress={retry} />
      </FocusGroup>
    </>
  );
}

function Row({ row, first }: { row: HomeRow; first: boolean }) {
  switch (row.kind) {
    case "continue_watching":
      return <Progress row={row} first={first} />;
    case "next_up":
      return <Strip title={rowName(row)} row={row} shape="wide" first={first} playsCard />;
    default:
      return <Strip title={rowName(row)} row={row} first={first} />;
  }
}

/** The title in progress as a hero, then the rest, wide, under Also in progress. */
function Progress({ row, first }: { row: HomeRow; first: boolean }) {
  const [hero, ...also] = row.entries;
  const card = progressing(hero, true);
  return (
    <>
      {card && <Hero card={card} first={first} />}
      {also.length > 0 && (
        <Strip
          title="Also in progress"
          row={{ ...row, entries: also }}
          shape="wide"
          progress
          playsCard
          first={false}
        />
      )}
    </>
  );
}

function Hero({ card, first }: { card: Progressing; first: boolean }) {
  const play = usePlay();
  const open = useOpen();
  const resume = () => play.request(card.play);
  const resumeKey = usePlayKey(resume);
  const detailsKey = usePlayKey(resume);
  useFirstFocus(first ? resumeKey.focusKey : undefined);
  const hero = useRef<HTMLDivElement>(null);
  // The hero's controls show it whole, from the top of the page.
  const toTop = () => hero.current?.closest(".page")?.scrollTo?.({ top: 0 });
  return (
    <div className="hero" ref={hero}>
      <Art path={card.hero} />
      <div className="hero-scrim" />
      <div className="hero-copy">
        <div className="eyebrow">{CONTINUE_WATCHING}</div>
        <div className="hero-title">{card.title}</div>
        {card.line && <div className="hero-line">{card.line}</div>}
        {card.place && <div className="hero-line">{card.place}</div>}
        <FocusGroup className="actions">
          <Button
            primary
            icon="play"
            title="Resume"
            focusKey={resumeKey.focusKey}
            onFocus={() => {
              resumeKey.onFocus();
              toTop();
            }}
            onPress={resume}
          />
          <Button
            title="Details"
            focusKey={detailsKey.focusKey}
            onFocus={() => {
              detailsKey.onFocus();
              toTop();
            }}
            onPress={() => open(card)}
          />
        </FocusGroup>
      </div>
      <Bar value={card.fraction} />
    </div>
  );
}

/** A titled row of the entries' tiles, posters unless `shape` says otherwise. */
function Strip(p: {
  title: string;
  row: HomeRow;
  first: boolean;
  shape?: Shape;
  /** Under Also in progress, a tile says what is left rather than what it is. */
  progress?: boolean;
  /** The Play key plays the title in progress or up next, as Resume does; elsewhere as its Play would. */
  playsCard?: boolean;
}) {
  return (
    <FocusGroup className="strip">
      <div className="strip-title">{p.title}</div>
      <div className="strip-list">
        {p.row.entries.map((e, i) => (
          <EntryTile
            key={e.item?.id ?? i}
            entry={e}
            shape={p.shape}
            progress={p.progress}
            playsCard={p.playsCard}
            first={p.first && i === 0}
          />
        ))}
      </div>
    </FocusGroup>
  );
}

function EntryTile(p: {
  entry: HomeEntry;
  shape?: Shape;
  progress?: boolean;
  playsCard?: boolean;
  first: boolean;
}) {
  const play = usePlay();
  const open = useOpen();
  const card = progressing(p.entry, false);
  const item = p.entry.item!;
  return (
    <Tile
      title={p.progress ? entryTitle(p.entry) : tileTitle(p.entry)}
      line={p.progress && card ? join(card.line, card.place) : entrySub(p.entry)}
      art={artKey(item, p.shape === "wide")}
      shape={p.shape}
      step={entryStep(p.entry)}
      progress={card?.fraction}
      onPlayKey={p.playsCard && card ? () => play.request(card.play) : play.title(item)}
      onPress={() => open(item)}
      first={p.first}
    />
  );
}
