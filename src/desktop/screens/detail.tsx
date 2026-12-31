// A title's page, as the Mac's: the art beside the header, its controls and
// overview, then a movie's or episode's Details and what it leads to, a
// show's seasons or a season's episodes.
import { artKey } from "@rabbit-ears/core/artwork";
import { MARK_UNWATCHED, MARK_WATCHED } from "@rabbit-ears/core/copy";
import {
  epCode,
  epTitle,
  playFraction,
  title as itemTitle,
  type Item,
} from "@rabbit-ears/core/data";
import { editionLabel, preselect, resumes } from "@rabbit-ears/core/editions";
import {
  formatParts,
  join,
  left,
  plural,
  runtime,
  subtitles,
  VERDICT,
} from "@rabbit-ears/core/format";
import type { Schemas } from "@rabbit-ears/core";
import type { WatchStep } from "@rabbit-ears/core/watched";
import { Captions, CircleCheck, Monitor, Play, RotateCcw, Sun, Volume2, Zap } from "lucide-static";
import { useEffect, useState, type ReactNode } from "react";
import {
  audioLabel,
  audioPick,
  detailStep,
  episodeHeading,
  episodeLine,
  fileSize,
  genres,
  loadDetail,
  neighbors,
  anyShow,
  playFile,
  playableHeading,
  ratingOf,
  relatedLine,
  shows,
  seasonTile,
  seasonTitle,
  videoLine,
  withYear,
  type Detail,
  type MediaFile,
  type Track,
} from "../../shared/app/detail";
import { stepOf } from "../../shared/app/home";
import { yearOf } from "../../shared/app/library";
import { resumeOrStart, savedEdition } from "../../shared/app/play-key";
import { useModel } from "../../shared/ui/model-context";
import { useMarkWatched } from "../../shared/ui/mark-watched";
import { usePlayability } from "../../shared/ui/playability";
import { useLoad } from "../../shared/ui/load";
import { useReady } from "../../shared/ui/ready";
import { useChanges } from "../../shared/ui/shown";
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
  } = useLoad("detail.load", () => loadDetail(model.viewer, params.id, (c, e) => model.fail(c, e)));
  useEffect(() => reload(), [reload]);
  useChanges(
    (changes) => {
      if (d && (!changes.length || changes.some((c) => shows(d, c)))) reload();
    },
    (c) => !!d && anyShow(d, c),
  );
  usePageTitle(
    d &&
      (d.item.kind === "season" && d.show
        ? `${itemTitle(d.show)} · ${seasonTitle(d.item)}`
        : itemTitle(d.item)),
  );
  useReady(d && `detail ${itemTitle(d.item)}`);
  if (!d)
    return (
      <div className="page">
        {failed ? <Message text="Not available" retry={reload} /> : <Message text="Loading…" />}
      </div>
    );
  return (
    <div className="page detail">
      {d.item.kind === "show" || d.item.kind === "season" ? (
        <GroupDetail d={d} />
      ) : (
        <PlayableDetail d={d} />
      )}
    </div>
  );
}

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

/** The Audio, Subtitles, Video and File lines; File only where the page is not an episode's. */
function Specs({ file, audio, episode }: { file: MediaFile; audio?: Track; episode: boolean }) {
  const subs = file.tracks.filter((t) => t.kind === "subtitle");
  const name = file.path.split(/[\\/]/).pop();
  const rows: [string, string | undefined][] = [
    ["Audio", audio && audioLabel(audio)],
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
function PlayableDetail({ d }: { d: Detail }) {
  const play = usePlay();
  const markWatched = useMarkWatched(d);
  const { item } = d;
  const episode = item.kind === "episode";
  const state = d.states.get(item.id);
  const eds = item.editions ?? [];
  const [picked, pick] = useState<string>();
  // A title of one edition offers no choice and names none, as the position's own plays.
  const editionId = eds.length > 1 ? (picked ?? preselect(eds, state).id) : savedEdition(state);
  const resuming = resumes(eds, state, editionId);
  const minutes = item.metadata?.runtimeMinutes;
  const heading = playableHeading(d);
  const file = playFile(d, editionId);
  const [audioPicked, pickAudio] = useState<string>();
  const audio = audioPick(file, audioPicked);
  const verdict = usePlayability(item.id);
  return (
    <>
      <div className="detail-top">
        <div className={"detail-art" + (episode ? " still" : "")}>
          <Art path={artKey(item, episode)} />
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
              onClick={() =>
                play.request(resumeOrStart(item.id, resuming, editionId, audio.audioTrackId))
              }
            >
              <Svg svg={Play} size={14} />
              {resuming ? "Resume" : "Play"}
            </button>
            {resuming ? (
              <button
                className="square"
                aria-label="Start over"
                title="Start over"
                onClick={() =>
                  play.request(resumeOrStart(item.id, false, editionId, audio.audioTrackId))
                }
              >
                <Svg svg={RotateCcw} size={16} />
              </button>
            ) : null}
            {eds.length > 1 ? (
              <select aria-label="Edition" value={editionId} onChange={(e) => pick(e.target.value)}>
                {eds.map((e) => (
                  <option key={e.id} value={e.id}>
                    {editionLabel(e)}
                  </option>
                ))}
              </select>
            ) : null}
            {audio.tracks.length && audio.shown ? (
              <select
                aria-label="Audio"
                value={audio.shown.id}
                onChange={(e) => pickAudio(e.target.value)}
              >
                {audio.tracks.map((t) => (
                  <option key={t.id} value={t.id}>
                    {audioLabel(t)}
                  </option>
                ))}
              </select>
            ) : null}
            <WatchedButton step={stepOf(state, minutes)} onPress={markWatched} />
          </div>
          {item.metadata?.overview ? <p className="overview">{item.metadata.overview}</p> : null}
        </div>
      </div>
      {file ? <Specs file={file} audio={audio.shown} episode={episode} /> : null}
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

/** A related title; with replace it opens in place of this page, so Back returns to where it was opened from. */
function RelatedCard(p: { item: Item; caption?: string; wide?: boolean; replace?: boolean }) {
  const { item, caption, wide } = p;
  const play = usePlay();
  const nav = useNav();
  return (
    <Card
      title={caption ?? itemTitle(item)}
      line={relatedLine(item)}
      art={artKey(item, wide)}
      shape={wide ? "wide" : "poster"}
      width={wide ? 224 : 120}
      onOpen={() => {
        if (p.replace) nav.back();
        nav.push("detail", { id: item.id });
      }}
      onPlay={play.title(item)}
    />
  );
}

/** Next, then Previous, side by side, each only when there is one. */
function Neighbors({ d }: { d: Detail }) {
  const sides = neighbors(d);
  if (!sides.length) return null;
  return (
    <div className="neighbors">
      {sides.map((s) => (
        <Shelf key={s.heading} title={s.heading}>
          <RelatedCard wide replace item={s.item} caption={s.caption} />
        </Shelf>
      ))}
    </div>
  );
}

/** A show or a season: its Play or Resume for the right episode, then its seasons or episodes. */
function GroupDetail({ d }: { d: Detail }) {
  const play = usePlay();
  const open = useOpen();
  const markWatched = useMarkWatched(d);
  const { item } = d;
  const show = item.kind === "show";
  const target = d.target;
  const targetState = target && d.states.get(target.episode.id);
  const targetMinutes = target?.episode.metadata?.runtimeMinutes;
  const first = d.episodes[0];
  const minutes =
    item.metadata?.runtimeMinutes ??
    d.show?.metadata?.runtimeMinutes ??
    (show ? undefined : first?.metadata?.runtimeMinutes);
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
                  onClick={() =>
                    play.request(
                      resumeOrStart(
                        target.episode.id,
                        target.resume,
                        savedEdition(d.states.get(target.episode.id)),
                      ),
                    )
                  }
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
              const tile = seasonTile(d, s);
              return (
                <Card
                  key={s.id}
                  title={seasonTitle(s)}
                  line={tile.line}
                  art={s.posterUrl ?? item.posterUrl}
                  width={120}
                  step={tile.step}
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
      <button className="episode-open" aria-current={p.current || undefined} onClick={p.onOpen}>
        <div className="episode-still">
          <Art path={artKey(item, true)} />
          <WatchDot step={stepOf(state, minutes)} />
          <Bar value={playFraction(item, d.states)} />
        </div>
        <div className="episode-text">
          <div className="episode-title">{heading}</div>
          <div className="episode-line">{episodeLine(item, state)}</div>
          {item.metadata?.overview ? (
            <div className="episode-overview">{item.metadata.overview}</div>
          ) : null}
        </div>
      </button>
      <PlayButton label={`Play ${heading}`} onPlay={p.onPlay} />
    </div>
  );
}
