// A title's page, as the Mac's: the art beside the header, its controls and
// overview, then a movie's or episode's Details and what it leads to, a
// show's seasons or a season's episodes.
import { MARK_UNWATCHED, MARK_WATCHED } from "@rabbit-ears/core/copy";
import {
  epCode,
  epTitle,
  inProgress,
  playFraction,
  playTarget,
  title as itemTitle,
  type Item,
} from "@rabbit-ears/core/data";
import {
  airDate,
  episodeSub,
  formatParts,
  join,
  left,
  plural,
  runtime,
  seasonSub,
  subtitles,
  VERDICT,
} from "@rabbit-ears/core/format";
import { ok, type Schemas } from "@rabbit-ears/core";
import { containerStep, countsOf, type WatchStep } from "@rabbit-ears/core/watched";
import { Captions, CircleCheck, Monitor, Play, RotateCcw, Sun, Volume2, Zap } from "lucide-static";
import { useEffect, useState, type ReactNode } from "react";
import {
  audioLabel,
  detailStep,
  episodeHeading,
  fileSize,
  genres,
  loadDetail,
  playFile,
  seasonTitle,
  toggleWatched,
  videoLine,
  withYear,
  type Detail,
  type MediaFile,
} from "../../shared/app/detail";
import { stepOf } from "../../shared/app/home";
import { yearOf } from "../../shared/app/library";
import { resumeOrStart } from "../../shared/app/play-key";
import { deviceSnapshot } from "../../shared/player/capabilities";
import { useModel } from "../../shared/ui/model-context";
import { useReady } from "../../shared/ui/ready";
import { useNav, usePageTitle } from "../nav";
import type { Params } from "../routes";
import {
  Art,
  Bar,
  Card,
  Message,
  PlayButton,
  Svg,
  WatchDot,
  WatchMark,
  useLoad,
  useOpen,
  usePlay,
} from "../ui";

const FORMAT_ICONS: Record<string, string> = {
  monitor: Monitor,
  sun: Sun,
  "volume-2": Volume2,
  captions: Captions,
};

export function DetailPage({ params }: { params: Params }) {
  const model = useModel();
  const {
    value: d,
    failed,
    reload,
  } = useLoad("detail.load", () => loadDetail(model.viewer, params.id));
  useEffect(() => reload(), [reload]);
  usePageTitle(
    d &&
      (d.item.kind === "season" && d.show
        ? `${itemTitle(d.show)} · ${seasonTitle(d.item)}`
        : itemTitle(d.item)),
  );
  useReady(d && `detail ${itemTitle(d.item)}`);
  if (!d)
    return (
      <div className="page">{failed ? <Message text="Not available" retry={reload} /> : null}</div>
    );
  return (
    <div className="page detail">
      {d.item.kind === "show" || d.item.kind === "season" ? (
        <GroupDetail d={d} reload={reload} />
      ) : (
        <PlayableDetail d={d} reload={reload} />
      )}
    </div>
  );
}

/** A season opened by its own route is a Detail of that season. */
export const SeasonPage = DetailPage;

/** The rating a movie has, which a show's seasons and episodes take from it. */
const ratingOf = (i: Item, show?: Item) =>
  (i.kind === "movie" ? i : (show ?? i))?.metadata?.contentRating || undefined;

function Header(p: {
  eyebrow?: Item[];
  title: string;
  rating?: string;
  facts?: string;
  left?: string;
  format?: ReturnType<typeof formatParts>;
}) {
  const open = useOpen();
  return (
    <div className="detail-header">
      {p.eyebrow?.length ? (
        <div className="eyebrow-links">
          {p.eyebrow.map((e, i) => (
            <span key={e.id}>
              {i > 0 ? " · " : null}
              <button className="link" onClick={() => open(e)}>
                {e.kind === "season" ? seasonTitle(e) : itemTitle(e)}
              </button>
            </span>
          ))}
        </div>
      ) : null}
      <h1>
        {p.title}
        {p.rating ? <span className="rating">{p.rating}</span> : null}
      </h1>
      {p.facts || p.left ? <div className="facts">{join(p.facts, p.left)}</div> : null}
      {p.format?.length ? (
        <div className="format-line">
          {p.format.map((part) => (
            <span key={part.icon}>
              <Svg svg={FORMAT_ICONS[part.icon] ?? Monitor} size={14} />
              {part.text}
            </span>
          ))}
        </div>
      ) : null}
    </div>
  );
}

/** How this device would play the title now; none until the server says, or when it cannot. */
function usePlayability(itemId: string) {
  const model = useModel();
  const [verdict, setVerdict] = useState<Schemas["Verdict"]>();
  useEffect(() => {
    let live = true;
    deviceSnapshot(model.base!)
      .then((body) =>
        ok(model.api.POST("/items/{itemId}/playability", { params: { path: { itemId } }, body })),
      )
      .then((p) => live && setVerdict(p.verdict))
      .catch(() => {});
    return () => {
      live = false;
    };
  }, [model, itemId]);
  return verdict;
}

function PlayabilityLine({ verdict }: { verdict: Schemas["Verdict"] }) {
  const direct = verdict === "direct_play";
  const label = VERDICT[verdict];
  if (!label) return null;
  return (
    <div className={"playability" + (direct ? " direct" : "")}>
      <Svg svg={direct ? CircleCheck : Zap} size={14} />
      {`${label} on this device`}
    </div>
  );
}

function WatchedButton({ step, onPress }: { step: WatchStep; onPress: () => void }) {
  const label = step >= 100 ? MARK_UNWATCHED : MARK_WATCHED;
  return (
    <button className="square" aria-label={label} title={label} onClick={onPress}>
      <WatchMark step={step} size={16} />
    </button>
  );
}

function useMarkWatched(d: Detail, reload: () => void) {
  const model = useModel();
  return () =>
    toggleWatched(model.viewer, d)
      .then(reload)
      .catch((e) => model.fail("detail.watched", e, "Couldn’t save that."));
}

/** The Audio, Subtitles, Video and File lines; File only where the page is not an episode's. */
function Specs({ file, episode }: { file: MediaFile; episode: boolean }) {
  const audio = file.tracks.filter((t) => t.kind === "audio");
  const main = audio.find((t) => t.isDefault) ?? audio[0];
  const subs = file.tracks.filter((t) => t.kind === "subtitle");
  const name = file.path.split(/[\\/]/).pop();
  const rows: [string, string | undefined][] = [
    ["Audio", main && audioLabel(main)],
    ["Subtitles", subs.length ? subtitles(subs) : undefined],
    ["Video", videoLine(file)],
    ["File", episode ? undefined : join(name, fileSize(file.sizeBytes))],
  ];
  return (
    <section className="details">
      <h2>Details</h2>
      <dl>
        {rows.map(([key, value]) =>
          value ? (
            <div key={key}>
              <dt>{key}</dt>
              <dd>{value}</dd>
            </div>
          ) : null,
        )}
      </dl>
    </section>
  );
}

/** A movie or an episode: the things that play. */
function PlayableDetail({ d, reload }: { d: Detail; reload: () => void }) {
  const play = usePlay();
  const markWatched = useMarkWatched(d, reload);
  const { item } = d;
  const episode = item.kind === "episode";
  const state = d.states.get(item.id);
  const resuming = inProgress(state);
  const minutes = item.metadata?.runtimeMinutes;
  const heading = episode
    ? {
        eyebrow: [d.show, d.season].filter((x): x is Item => !!x),
        title: episodeHeading(item),
        facts: join(runtime(minutes), airDate(item.metadata?.releaseDate)),
      }
    : { title: withYear(item), facts: join(runtime(minutes), genres(item)) };
  const file = playFile(d);
  const verdict = usePlayability(item.id);
  return (
    <>
      <div className="detail-top">
        <div className={"detail-art" + (episode ? " still" : "")}>
          <Art path={episode ? (item.backdropUrl ?? item.posterUrl) : item.posterUrl} />
          {resuming ? <Bar value={playFraction(item, d.states)} /> : null}
        </div>
        <div className="detail-info">
          <Header
            {...heading}
            rating={ratingOf(item, d.show)}
            left={resuming && minutes && state ? left(minutes, state.positionMs) : undefined}
            format={file && formatParts(file.tracks)}
          />
          {verdict ? <PlayabilityLine verdict={verdict} /> : null}
          <div className="detail-actions">
            <button
              className="primary"
              onClick={() => play.request(resumeOrStart(item.id, resuming))}
            >
              <Svg svg={Play} size={14} />
              {resuming ? "Resume" : "Play"}
            </button>
            {resuming ? (
              <button
                className="square"
                aria-label="Start over"
                title="Start over"
                onClick={() => play.request({ id: item.id, positionMs: 0 })}
              >
                <Svg svg={RotateCcw} size={16} />
              </button>
            ) : null}
            <WatchedButton step={stepOf(state)} onPress={markWatched} />
          </div>
          {item.metadata?.overview ? <p className="overview">{item.metadata.overview}</p> : null}
        </div>
      </div>
      {file ? <Specs file={file} episode={episode} /> : null}
      {!episode
        ? (d.related?.collections ?? []).map((r) => (
            <Shelf key={r.collection.id} title={r.collection.name}>
              {r.items.map((i) => (
                <RelatedCard key={i.id} item={i} />
              ))}
            </Shelf>
          ))
        : null}
      <Neighbors d={d} />
    </>
  );
}

function Shelf({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="strip" aria-label={title}>
      <h2>{title}</h2>
      <div className="strip-list">{children}</div>
    </section>
  );
}

/** A related title, which opens in place of this page, so Back returns to where it was opened from. */
function RelatedCard({ item, caption, wide }: { item: Item; caption?: string; wide?: boolean }) {
  const play = usePlay();
  const nav = useNav();
  return (
    <Card
      title={caption ?? itemTitle(item)}
      line={
        item.kind === "episode"
          ? episodeSub(item)
          : join(runtime(item.metadata?.runtimeMinutes), yearOf(item))
      }
      art={wide ? (item.backdropUrl ?? item.posterUrl) : item.posterUrl}
      shape={wide ? "wide" : "poster"}
      width={wide ? 224 : 120}
      onOpen={() => {
        nav.back();
        nav.push("detail", { id: item.id });
      }}
      onPlay={play.title(item)}
    />
  );
}

/** Next, then Previous, side by side, each only when there is one. */
function Neighbors({ d }: { d: Detail }) {
  const episode = d.item.kind === "episode";
  const sides = [
    d.related?.next && { heading: `Next ${episode ? "episode" : "film"}`, item: d.related.next },
    d.related?.previous && {
      heading: `Previous ${episode ? "episode" : "film"}`,
      item: d.related.previous,
    },
  ].filter((x): x is { heading: string; item: Item } => !!x);
  if (!sides.length) return null;
  return (
    <div className="neighbors">
      {sides.map((s) => (
        <Shelf key={s.heading} title={s.heading}>
          <RelatedCard
            wide
            item={s.item}
            caption={`${
              s.item.kind === "episode" && s.item.episodeNumber ? `${s.item.episodeNumber}. ` : ""
            }${itemTitle(s.item)}`}
          />
        </Shelf>
      ))}
    </div>
  );
}

/** A show or a season: its Play or Resume for the right episode, then its seasons or episodes. */
function GroupDetail({ d, reload }: { d: Detail; reload: () => void }) {
  const play = usePlay();
  const open = useOpen();
  const markWatched = useMarkWatched(d, reload);
  const { item } = d;
  const show = item.kind === "show";
  const target = playTarget(d.episodes, d.states);
  const targetState = target && d.states.get(target.episode.id);
  const targetMinutes = target?.episode.metadata?.runtimeMinutes;
  const first = d.episodes[0];
  const minutes =
    item.metadata?.runtimeMinutes ??
    d.show?.metadata?.runtimeMinutes ??
    first?.metadata?.runtimeMinutes;
  const regular = d.seasons.filter((s) => s.seasonNumber !== 0).length;
  const yr = yearOf(item) ?? (first && yearOf(first));
  const heading = show
    ? {
        title: withYear(item),
        facts: join(runtime(minutes), regular > 0 && plural(regular, "season"), genres(item)),
      }
    : {
        eyebrow: d.show ? [d.show] : [],
        title: `${seasonTitle(item)}${yr ? ` (${yr})` : ""}`,
        facts: join(
          runtime(minutes),
          d.episodes.length > 0 && plural(d.episodes.length, "episode"),
        ),
      };
  return (
    <>
      <div className="detail-top">
        <div className="detail-art group">
          <Art path={item.posterUrl ?? d.show?.posterUrl} />
        </div>
        <div className="detail-info">
          <Header
            {...heading}
            rating={ratingOf(item, d.show)}
            left={
              target?.resume && targetState && targetMinutes
                ? left(targetMinutes, targetState.positionMs)
                : undefined
            }
          />
          <div className="detail-actions">
            {target ? (
              <>
                <button
                  className="primary"
                  onClick={() => play.request(resumeOrStart(target.episode.id, target.resume))}
                >
                  <Svg svg={Play} size={14} />
                  {target.resume ? "Resume" : "Play"}
                </button>
                <span className="span">
                  {join(epCode(target.episode), epTitle(target.episode))}
                </span>
              </>
            ) : null}
            <WatchedButton step={detailStep(d)} onPress={markWatched} />
          </div>
          {item.metadata?.overview ? <p className="overview">{item.metadata.overview}</p> : null}
        </div>
      </div>
      {show ? (
        d.seasons.length ? (
          <Shelf title="Seasons">
            {d.seasons.map((s) => {
              const eps = d.episodes.filter((e) => e.parentId === s.id);
              return (
                <Card
                  key={s.id}
                  title={seasonTitle(s)}
                  line={seasonSub(s, eps.length, minutes, eps[0])}
                  art={s.posterUrl ?? item.posterUrl}
                  width={120}
                  step={containerStep(countsOf(eps, d.states))}
                  onOpen={() => open(s)}
                  onPlay={play.title(s)}
                />
              );
            })}
          </Shelf>
        ) : null
      ) : (
        <section className="episodes" aria-label="Episodes">
          <h2>Episodes</h2>
          {d.episodes.map((e) => (
            <EpisodeRow
              key={e.id}
              d={d}
              item={e}
              current={e.id === target?.episode.id}
              onOpen={() => open(e)}
              onPlay={play.title(e)}
            />
          ))}
        </section>
      )}
    </>
  );
}

function EpisodeRow(p: {
  d: Detail;
  item: Item;
  current: boolean;
  onOpen: () => void;
  onPlay: () => void;
}) {
  const { item, d } = p;
  const state = d.states.get(item.id);
  const minutes = item.metadata?.runtimeMinutes;
  const heading = episodeHeading(item);
  return (
    <div className={"episode" + (p.current ? " current" : "")}>
      <button className="episode-open" aria-label={heading} onClick={p.onOpen}>
        <div className="episode-still">
          <Art path={item.backdropUrl ?? item.posterUrl} />
          <WatchDot step={stepOf(state)} />
          <Bar value={playFraction(item, d.states)} />
        </div>
        <div className="episode-text">
          <div className="episode-title">{heading}</div>
          <div className="episode-line">
            {join(
              episodeSub(item),
              state && minutes && inProgress(state) && left(minutes, state.positionMs),
            )}
          </div>
          {item.metadata?.overview ? (
            <div className="episode-overview">{item.metadata.overview}</div>
          ) : null}
        </div>
      </button>
      <PlayButton label={`Play ${heading}`} onPlay={p.onPlay} />
    </div>
  );
}
