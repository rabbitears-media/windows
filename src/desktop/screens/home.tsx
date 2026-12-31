// Home, as on the Mac: the first title in progress as a hero with Resume and
// Details, the rest of Continue watching beside it under Also in progress,
// then a row of cards for each of the server's other rows.
import { artKey } from "@rabbit-ears/core/artwork";
import { CONTINUE_WATCHING } from "@rabbit-ears/core/copy";
import { join } from "@rabbit-ears/core/format";
import { Play } from "lucide-static";
import { useEffect } from "react";
import {
  entryStep,
  entrySub,
  loadHome,
  progressing,
  rowName,
  tileTitle,
  type HomeEntry,
  type HomeRow,
  type Progressing,
} from "../../shared/app/home";
import { useModel } from "../../shared/ui/model-context";
import { useLoad } from "../../shared/ui/load";
import { useReady } from "../../shared/ui/ready";
import { useChanges } from "../../shared/ui/shown";
import type { Params } from "../routes";
import { Art, Bar, Card, Message, Svg, WatchDot, useOpen, usePlay } from "../ui";

export function HomePage(_: { params: Params }) {
  const model = useModel();
  const { value: rows, failed, reload } = useLoad("home.load", () => loadHome(model.viewer));
  useEffect(() => reload(), [reload]);
  useChanges(reload);
  useReady(rows && "home");
  return (
    <div className="page home">
      {!rows ? (
        failed ? (
          <Message text="Home isn’t available right now." retry={reload} />
        ) : (
          <Message text="Loading…" />
        )
      ) : !rows.length ? (
        <Message text="Nothing here yet." />
      ) : (
        rows.map((row, i) => <Row key={`${row.kind}-${row.occasion?.id ?? i}`} row={row} />)
      )}
    </div>
  );
}

function Row({ row }: { row: HomeRow }) {
  switch (row.kind) {
    case "continue_watching":
      return <Progress row={row} />;
    case "next_up":
      return <Strip title={rowName(row)} entries={row.entries} shape="wide" plays />;
    default:
      return <Strip title={rowName(row)} entries={row.entries} />;
  }
}

function Progress({ row }: { row: HomeRow }) {
  const [first, ...also] = row.entries;
  const hero = progressing(first, true);
  if (!hero) return null;
  return (
    <div className="hero-row">
      <Hero card={hero} wide={!also.length} />
      {also.length ? (
        <section className="also" aria-label="Also in progress">
          <h3>Also in progress</h3>
          {also.slice(0, 3).map((e, i) => (
            <InProgressRow key={e.item?.id ?? i} entry={e} />
          ))}
        </section>
      ) : null}
    </div>
  );
}

function Hero({ card, wide }: { card: Progressing; wide: boolean }) {
  const play = usePlay();
  const open = useOpen();
  return (
    <div className={"hero" + (wide ? " wide" : "")}>
      <Art path={card.hero} />
      <div className="hero-scrim" />
      <div className="hero-copy">
        <div className="eyebrow">{CONTINUE_WATCHING}</div>
        <div className="hero-title">{card.title}</div>
        {card.line ? <div className="hero-line">{card.line}</div> : null}
        {card.place ? <div className="hero-place">{card.place}</div> : null}
        <div className="hero-actions">
          <button className="primary" onClick={() => play.request(card.play)}>
            <Svg svg={Play} size={14} />
            Resume
          </button>
          <button className="secondary" onClick={() => open(card)}>
            Details
          </button>
        </div>
      </div>
      <Bar value={card.fraction} />
    </div>
  );
}

/** One more title in progress, which plays where it was on a click, as the Mac's row does. */
function InProgressRow({ entry }: { entry: HomeEntry }) {
  const play = usePlay();
  const card = progressing(entry, false);
  if (!card) return null;
  return (
    <button
      className="in-progress"
      aria-label={`Play ${card.title}`}
      onClick={() => play.request(card.play)}
    >
      <div className="thumb">
        <Art path={card.art} />
        <WatchDot step={card.step} />
      </div>
      <div className="in-progress-text">
        <div className="tile-title">{card.title}</div>
        <div className="tile-line">{join(card.line, card.place)}</div>
        <Bar value={card.fraction} />
      </div>
    </button>
  );
}

function Strip(p: { title: string; entries: HomeEntry[]; shape?: "wide"; plays?: boolean }) {
  return (
    <section className="strip" aria-label={p.title}>
      <h2>{p.title}</h2>
      <div className="strip-list">
        {p.entries.map((e, i) => (
          <EntryCard key={e.item?.id ?? i} entry={e} shape={p.shape} plays={p.plays} />
        ))}
      </div>
    </section>
  );
}

function EntryCard(p: { entry: HomeEntry; shape?: "wide"; plays?: boolean }) {
  const play = usePlay();
  const open = useOpen();
  const item = p.entry.item!;
  const card = progressing(p.entry, false);
  const wide = p.shape === "wide";
  return (
    <Card
      title={tileTitle(p.entry)}
      line={entrySub(p.entry)}
      art={artKey(item, wide)}
      shape={p.shape}
      width={wide ? 224 : 120}
      step={entryStep(p.entry)}
      progress={card?.fraction}
      plays={p.plays}
      onOpen={() => open(item)}
      // Up next plays the episode it names, as Resume would; elsewhere as the title's Play would.
      onPlay={p.plays && card ? () => play.request(card.play) : play.title(item)}
    />
  );
}
