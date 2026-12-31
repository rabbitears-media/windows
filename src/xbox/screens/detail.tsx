// Movie, show, season or episode details, by the item's kind, as on Vega: the
// poster and header with the controls beneath, then what the title leads to.
// A season's page lists its episodes down the right. Back pops the page.
import { setFocus } from "@noriginmedia/norigin-spatial-navigation";
import { artKey } from "@rabbit-ears/core/artwork";
import { MARK_UNWATCHED, MARK_WATCHED, TRY_AGAIN } from "@rabbit-ears/core/copy";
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
import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useRef,
  useState,
  type ComponentProps,
  type ReactNode,
} from "react";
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
  playFile,
  playableHeading,
  ratingOf,
  relatedLine,
  seasonTile,
  seasonTitle,
  shows,
  videoLine,
  withYear,
  type Detail,
  type MediaFile,
  type Track,
} from "../../shared/app/detail";
import { stepOf } from "../../shared/app/home";
import { yearOf } from "../../shared/app/library";
import { resumeOrStart, savedEdition, type PlayRequest } from "../../shared/app/play-key";
import { useChanges } from "../../shared/ui/shown";
import { Button, FocusGroup, useFocusRef } from "../focus";
import { Icon, WatchMark, type IconName } from "../icon";
import { useMarkWatched } from "../../shared/ui/mark-watched";
import { usePlayability } from "../../shared/ui/playability";
import { useModel } from "../../shared/ui/model-context";
import { useCommand, useNav, type Params } from "../nav";
import { useReady } from "../../shared/ui/ready";
import { Art, Bar, PlayKeyScope, Tile, WatchDot, useOpen, usePlay, usePlayKey } from "../tiles";
import "../browse.css";

/** One title's page for the active profile, read again after a change to what it shows. */
function useDetail(id: string) {
  const model = useModel();
  const [d, setD] = useState<Detail>();
  const [failed, setFailed] = useState(false);
  const load = useCallback(
    () =>
      loadDetail(model.viewer, id)
        .then((x) => {
          setD(x);
          setFailed(false);
        })
        .catch((e) => {
          model.fail("detail.load", e);
          setFailed(true);
        }),
    [model, id],
  );
  useEffect(() => {
    load();
  }, [load]);
  useChanges((changes) => {
    if (d && changes.some((c) => shows(d, c))) load();
  });
  return { d, failed, load };
}

export function DetailScreen({ params }: { params: Params }) {
  const { d, failed, load } = useDetail(params.id);
  useReady(d && `detail ${itemTitle(d.item)}`);
  if (!d)
    return (
      <div className="page browse">
        {failed ? (
          <>
            <div className="message">Not available</div>
            <FocusGroup className="message-row" autoFocus>
              <Button title={TRY_AGAIN} onPress={load} />
            </FocusGroup>
          </>
        ) : (
          <div className="message">Loading…</div>
        )}
      </div>
    );
  switch (d.item.kind) {
    case "show":
      return <ShowDetail d={d} />;
    case "season":
      return <SeasonDetail d={d} />;
    default:
      return <PlayableDetail d={d} />;
  }
}

/** Scrolls the page to its top, so a focused header control shows the header whole. */
const TopContext = createContext<() => void>(() => {});

function usePageTop() {
  const page = useRef<HTMLDivElement>(null);
  return { page, toTop: () => page.current?.scrollTo?.({ top: 0 }) };
}

/** A control of the header: focusing it shows the header whole. */
function HeaderButton(p: ComponentProps<typeof Button>) {
  const toTop = useContext(TopContext);
  return (
    <Button
      {...p}
      onFocus={() => {
        p.onFocus?.();
        toTop();
      }}
    />
  );
}

function Header(p: {
  eyebrow?: Item[];
  title: string;
  rating?: string;
  facts?: string;
  format?: ReturnType<typeof formatParts>;
  left?: string;
}) {
  const open = useOpen();
  return (
    <div>
      {p.eyebrow?.length ? (
        <FocusGroup className="detail-eyebrow">
          {p.eyebrow.map((e) => (
            <HeaderButton
              key={e.id}
              className="link"
              title={e.kind === "season" ? seasonTitle(e) : itemTitle(e)}
              onPress={() => open(e)}
            />
          ))}
        </FocusGroup>
      ) : null}
      <h1 className="detail-title">
        {p.title}
        {p.rating ? <span className="rating">{p.rating}</span> : null}
      </h1>
      {p.facts ? <div className="detail-facts">{p.facts}</div> : null}
      {p.format?.length ? (
        <div className="format-line">
          {p.format.map((part) => (
            <span key={part.icon}>
              <Icon name={part.icon} size={32} />
              {part.text}
            </span>
          ))}
        </div>
      ) : null}
      {p.left ? <div className="detail-left">{p.left}</div> : null}
    </div>
  );
}

/** The Audio, Subtitles, Video and File lines under a page's overview; File only where the page is not an episode's. */
function Specs(p: {
  file: MediaFile;
  audio?: Track;
  episode: boolean;
  verdict?: Schemas["Verdict"];
}) {
  const { file, episode } = p;
  const subs = file.tracks.filter((t) => t.kind === "subtitle");
  const video = videoLine(file);
  const how = p.verdict && VERDICT[p.verdict];
  const rows: [string, string | undefined][] = [
    ["Audio", p.audio && audioLabel(p.audio)],
    ["Subtitles", subs.length ? subtitles(subs) : undefined],
    ["Video", video && join(video, how && `${how} on this device`)],
    ["File", episode ? undefined : fileSize(file.sizeBytes)],
  ];
  return (
    <dl className="specs">
      {rows.map(([name, value]) =>
        value ? (
          <div key={name}>
            <dt>{name}</dt>
            <dd>{value}</dd>
          </div>
        ) : null,
      )}
    </dl>
  );
}

function WatchedButton(p: { step: WatchStep; onPress: () => void; autoFocus?: boolean }) {
  const watched = p.step >= 100;
  return (
    <HeaderButton
      className={"icon-only" + (watched ? "" : " tinted")}
      label={watched ? MARK_UNWATCHED : MARK_WATCHED}
      autoFocus={p.autoFocus}
      onPress={p.onPress}
    >
      <WatchMark step={p.step} size={36} />
    </HeaderButton>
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
  // No position resumes from the server's watch state.
  const start = () => play.request(resumeOrStart(item.id, resuming, editionId, audio.audioTrackId));
  const verdict = usePlayability(item.id);
  const { page, toTop } = usePageTop();
  return (
    <PlayKeyScope fallback={start}>
      <TopContext.Provider value={toTop}>
        <div className="page detail" ref={page}>
          <div className="detail-head">
            <div className={"detail-art" + (episode ? " still" : "")}>
              <Art path={artKey(item, episode)} />
              {resuming ? <Bar value={playFraction(item, d.states)} /> : null}
            </div>
            <div className="detail-info">
              <Header
                {...heading}
                rating={ratingOf(item, d.show)}
                format={file && formatParts(file.tracks)}
                left={resuming && minutes && state ? left(minutes, state.positionMs) : undefined}
              />
              <FocusGroup className="actions">
                <HeaderButton
                  primary
                  autoFocus
                  icon="play"
                  title={resuming ? "Resume" : "Play"}
                  onPress={start}
                />
                {resuming ? (
                  <HeaderButton
                    icon="rotate-ccw"
                    title="Start over"
                    onPress={() =>
                      play.request(resumeOrStart(item.id, false, editionId, audio.audioTrackId))
                    }
                  />
                ) : null}
                {eds.length > 1 && editionId ? (
                  <Choice
                    label="Edition"
                    focusKey="detail-edition"
                    value={editionId}
                    shown={eds.find((e) => e.id === editionId)?.name ?? ""}
                    options={eds.map((e) => ({ key: e.id, title: editionLabel(e) }))}
                    pick={pick}
                  />
                ) : null}
                {audio.tracks.length && audio.shown ? (
                  <Choice
                    label="Audio"
                    focusKey="detail-audio"
                    icon="volume-2"
                    value={audio.shown.id}
                    shown={audioLabel(audio.shown)}
                    options={audio.tracks.map((t) => ({ key: t.id, title: audioLabel(t) }))}
                    pick={pickAudio}
                  />
                ) : null}
                <WatchedButton step={stepOf(state, minutes)} onPress={markWatched} />
              </FocusGroup>
              {item.metadata?.overview ? (
                <p className="detail-overview">{item.metadata.overview}</p>
              ) : null}
              {file ? (
                <Specs file={file} audio={audio.shown} episode={episode} verdict={verdict} />
              ) : null}
            </div>
          </div>
          {!episode
            ? (d.related?.collections ?? []).map((r) => (
                <Shelf key={r.collection.id} title={r.collection.name}>
                  {r.items.map((i) => (
                    <RelatedTile key={i.id} item={i} />
                  ))}
                </Shelf>
              ))
            : null}
          <Neighbors d={d} />
        </div>
      </TopContext.Provider>
    </PlayKeyScope>
  );
}

/**
 * A pick beside Play, as tvOS's Edition and Audio menus: the button names the choice, and its
 * press lists every option, B closing the list.
 */
function Choice(p: {
  label: string;
  focusKey: string;
  icon?: IconName;
  value: string;
  shown: string;
  options: { key: string; title: string }[];
  pick(key: string): void;
}) {
  const [open, setOpen] = useState(false);
  const close = () => {
    setOpen(false);
    setFocus(p.focusKey);
  };
  return (
    <div className="choice">
      <HeaderButton focusKey={p.focusKey} label={p.label} onPress={() => setOpen(!open)}>
        {p.icon ? <Icon name={p.icon} /> : null}
        <span>{p.shown}</span>
        <Icon name="chevron-down" />
      </HeaderButton>
      {open ? (
        <ChoiceMenu
          value={p.value}
          options={p.options}
          close={close}
          pick={(key) => {
            p.pick(key);
            close();
          }}
        />
      ) : null}
    </div>
  );
}

function ChoiceMenu(p: {
  value: string;
  options: { key: string; title: string }[];
  pick(key: string): void;
  close(): void;
}) {
  useCommand("back", () => p.close());
  return (
    <FocusGroup className="menu" boundary>
      {p.options.map((o) => (
        <Button
          key={o.key}
          label={o.title}
          autoFocus={o.key === p.value}
          onPress={() => p.pick(o.key)}
        >
          <span>{o.title}</span>
          {o.key === p.value ? (
            <span className="chosen">
              <Icon name="check" />
            </span>
          ) : null}
        </Button>
      ))}
    </FocusGroup>
  );
}

function Shelf({ title, children }: { title: string; children: ReactNode }) {
  return (
    <FocusGroup className="strip">
      <div className="strip-title">{title}</div>
      <div className="strip-list">{children}</div>
    </FocusGroup>
  );
}

function RelatedTile({ item, caption, wide }: { item: Item; caption?: string; wide?: boolean }) {
  const play = usePlay();
  const nav = useNav();
  return (
    <Tile
      title={caption ?? itemTitle(item)}
      line={relatedLine(item)}
      art={artKey(item, wide)}
      shape={wide ? "wide" : "poster"}
      onPlayKey={play.title(item)}
      // In place of this page, so Back returns to where it was opened from.
      onPress={() => {
        nav.pop();
        nav.push("detail", { id: item.id });
      }}
    />
  );
}

/** Next, then Previous, side by side, each only when there is one. */
function Neighbors({ d }: { d: Detail }) {
  const sides = neighbors(d);
  if (!sides.length) return null;
  return (
    <FocusGroup className="row detail-upnext">
      {sides.map((s) => (
        <div key={s.heading}>
          <div className="strip-title">{s.heading}</div>
          <div className="strip-list">
            <RelatedTile wide item={s.item} caption={s.caption} />
          </div>
        </div>
      ))}
    </FocusGroup>
  );
}

/** Play or Resume of the episode a show's or season's Play picks. */
function useContainerPlay(d: Detail) {
  const play = usePlay();
  const target = d.target;
  const request: PlayRequest | undefined =
    target &&
    resumeOrStart(target.episode.id, target.resume, savedEdition(d.states.get(target.episode.id)));
  return { target, run: () => request && play.request(request) };
}

/**
 * A show's or season's controls: Play or Resume with the episode it plays and
 * Watched. `stacked` gives Play a row of its own, with its episode beneath.
 */
function ContainerControls(p: { d: Detail; autoFocus?: boolean; stacked?: boolean }) {
  const markWatched = useMarkWatched(p.d);
  const { target, run } = useContainerPlay(p.d);
  const step = detailStep(p.d);
  const span = target ? (
    <div className="detail-span">{join(epCode(target.episode), epTitle(target.episode))}</div>
  ) : null;
  return (
    <FocusGroup className="actions">
      {target ? (
        <HeaderButton
          primary
          autoFocus={p.autoFocus}
          icon="play"
          title={target.resume ? "Resume" : "Play"}
          onPress={run}
        />
      ) : null}
      {!p.stacked && span}
      <WatchedButton step={step} onPress={markWatched} autoFocus={p.autoFocus && !target} />
      {p.stacked && span}
    </FocusGroup>
  );
}

/** The time left in the episode Play resumes, as `23m left in S1 E2`. */
function resumeLeft(d: Detail): string | undefined {
  const target = d.target;
  const state = target && d.states.get(target.episode.id);
  const minutes = target?.episode.metadata?.runtimeMinutes;
  return target?.resume && state && minutes
    ? `${left(minutes, state.positionMs)} in ${epCode(target.episode)}`
    : undefined;
}

/** A show: its seasons and a Resume for the right episode. */
function ShowDetail({ d }: { d: Detail }) {
  const { item } = d;
  const play = usePlay();
  const open = useOpen();
  const container = useContainerPlay(d);
  const regular = d.seasons.filter((s) => s.seasonNumber !== 0).length;
  const typical = item.metadata?.runtimeMinutes;
  const { page, toTop } = usePageTop();
  return (
    <PlayKeyScope fallback={container.run}>
      <TopContext.Provider value={toTop}>
        <div className="page detail" ref={page}>
          <div className="detail-head">
            <div className="detail-art">
              <Art path={item.posterUrl} />
            </div>
            <div className="detail-info">
              <Header
                title={withYear(item)}
                rating={ratingOf(item)}
                facts={join(
                  runtime(typical),
                  regular > 0 && plural(regular, "season"),
                  genres(item),
                )}
                left={resumeLeft(d)}
              />
              <ContainerControls d={d} autoFocus />
              {item.metadata?.overview ? (
                <p className="detail-overview">{item.metadata.overview}</p>
              ) : null}
              {d.seasons.length ? (
                <FocusGroup className="strip">
                  <div className="strip-title">Seasons</div>
                  <div className="strip-list">
                    {d.seasons.map((s) => {
                      const tile = seasonTile(d, s);
                      return (
                        <Tile
                          key={s.id}
                          title={seasonTitle(s)}
                          line={tile.line}
                          art={s.posterUrl ?? item.posterUrl}
                          step={tile.step}
                          onPlayKey={play.title(s)}
                          onPress={() => open(s)}
                        />
                      );
                    })}
                  </div>
                </FocusGroup>
              ) : null}
            </div>
          </div>
        </div>
      </TopContext.Provider>
    </PlayKeyScope>
  );
}

/** A season: the poster and actions on the left, its episodes down the right. */
function SeasonDetail({ d }: { d: Detail }) {
  const { item } = d;
  const play = usePlay();
  const open = useOpen();
  const container = useContainerPlay(d);
  const target = container.target?.episode.id ?? d.episodes[0]?.id;
  const first = d.episodes[0];
  const minutes =
    item.metadata?.runtimeMinutes ??
    d.show?.metadata?.runtimeMinutes ??
    first?.metadata?.runtimeMinutes;
  const yr = yearOf(item) ?? (first && yearOf(first));
  return (
    <PlayKeyScope fallback={container.run}>
      <div className="page season">
        <div className="season-side">
          <div className="detail-art">
            <Art path={item.posterUrl ?? d.show?.posterUrl} />
          </div>
          <Header
            eyebrow={d.show ? [d.show] : []}
            title={`${seasonTitle(item)}${yr ? ` (${yr})` : ""}`}
            rating={ratingOf(item, d.show)}
            facts={join(
              runtime(minutes),
              d.episodes.length > 0 && plural(d.episodes.length, "episode"),
            )}
          />
          <ContainerControls d={d} stacked autoFocus={!target} />
          {item.metadata?.overview ? (
            <p className="detail-overview">{item.metadata.overview}</p>
          ) : null}
        </div>
        <FocusGroup className="episodes">
          {d.episodes.map((e) => (
            <EpisodeRow
              key={e.id}
              d={d}
              item={e}
              current={e.id === target}
              onPlayKey={play.title(e)}
              onPress={() => open(e)}
            />
          ))}
        </FocusGroup>
      </div>
    </PlayKeyScope>
  );
}

function EpisodeRow(p: {
  d: Detail;
  item: Item;
  current: boolean;
  onPlayKey: () => void;
  onPress: () => void;
}) {
  const { item, d } = p;
  const playKey = usePlayKey(p.onPlayKey);
  const { ref, focused } = useFocusRef({
    focusKey: playKey.focusKey,
    onFocus: playKey.onFocus,
    onPress: p.onPress,
    autoFocus: p.current,
  });
  const state = d.states.get(item.id);
  const minutes = item.metadata?.runtimeMinutes;
  return (
    <div
      ref={ref}
      tabIndex={-1}
      role="button"
      aria-label={episodeHeading(item)}
      className={"episode" + (p.current ? " current" : "") + (focused ? " focused" : "")}
      onClick={p.onPress}
    >
      <div className="episode-still">
        <Art path={artKey(item, true)} />
        <WatchDot step={stepOf(state, minutes)} />
        <Bar value={playFraction(item, d.states)} />
      </div>
      <div className="episode-text">
        <div className="episode-title">{episodeHeading(item)}</div>
        <div className="episode-line">{episodeLine(item, state)}</div>
        {item.metadata?.overview ? (
          <div className="episode-line">{item.metadata.overview}</div>
        ) : null}
      </div>
    </div>
  );
}
