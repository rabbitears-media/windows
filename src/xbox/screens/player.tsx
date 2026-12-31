// The video player: the picture with its subtitles, and over it, while the
// controller is in use, the title, seek bar, Subtitles and, while a title follows, Next.
// Left and right skip by the profile's amounts, pausing on a pending position A or Play plays from;
// Back closes what is open, then the player, ending the session where it is.
// In an intro or credits, Skip Intro or Skip Credits shows and takes focus, so
// A skips it. At the end, unless it plays alone, a card offers what plays next.
import {
  getCurrentFocusKey,
  setFocus,
  useFocusable,
} from "@noriginmedia/norigin-spatial-navigation";
import { NEXT_UP } from "@rabbit-ears/core/copy";
import { clock } from "@rabbit-ears/core/format";
import { SKIP_LABEL, type Segment } from "@rabbit-ears/core/segments";
import { useCallback, useEffect, useReducer, useRef, useState, useSyncExternalStore } from "react";
import { subtitleLabel } from "../../shared/app/detail";
import { PlayerController, type SubtitleChoice } from "../../shared/player/controller";
import { usePosition } from "../../shared/player/position";
import { keepAwake } from "../../shared/platform/host";
import { controllerOptions, useAutoplay, useCountdown, useRolling } from "../../shared/ui/player";
import { Button, FocusGroup } from "../focus";
import { Icon } from "../icon";
import { useModel } from "../../shared/ui/model-context";
import { useCommand, useNav, type Params } from "../nav";
import { useReady } from "../../shared/ui/ready";
import "../player.css";

/** The controls fade this long after the last press while playing. */
const IDLE_MS = 5000;
const BAR = "player-bar";
const SUBTITLES = "player-subtitles";
const NEXT = "player-next";
const SKIP = "player-skip";

export function PlayerScreen({ params }: { params: Params }) {
  const model = useModel();
  const nav = useNav();
  const video = useRef<HTMLVideoElement>(null);
  const [c] = useState(
    () => new PlayerController(controllerOptions(model, params, /Xbox/i.test(navigator.userAgent))),
  );
  const [, redraw] = useReducer((n: number) => n + 1, 0);
  const [shown, setShown] = useState(true);
  const [target, setTarget] = useState<number>();
  // Whether it was playing when the pending position began: Back plays on only then.
  const resumes = useRef(false);
  const [menu, setMenu] = useState(false);
  const [autoplay, autoplayOn] = useAutoplay(model);
  const idle = useRef<ReturnType<typeof setTimeout>>(undefined);

  useEffect(() => {
    const off = c.subscribe(redraw);
    void c.open(video.current!);
    return () => {
      off();
      void c.close();
    };
  }, [c]);

  const hideSoon = useCallback(() => {
    clearTimeout(idle.current);
    idle.current = setTimeout(() => setShown(false), IDLE_MS);
  }, []);
  // Any key shows the controls, and does what it does as well.
  useEffect(() => {
    const onKey = () => {
      setShown(true);
      hideSoon();
    };
    window.addEventListener("keydown", onKey, true);
    return () => {
      window.removeEventListener("keydown", onKey, true);
      clearTimeout(idle.current);
    };
  }, [hideSoon]);
  // Counted from when the picture starts, not from while it loads.
  const rolling = useRolling(c, hideSoon);

  const leave = () => {
    void c.close();
    nav.pop();
  };
  const ended = c.ended;
  useEffect(() => {
    if (!ended) return;
    void c.close();
    nav.pop();
  }, [ended, c, nav]);
  const notice = c.notice;
  useEffect(() => {
    if (notice === undefined) return;
    void c.close();
    nav.pop();
    model.tell(notice);
  }, [notice, c, nav, model]);

  const profile = model.profile;
  const behind = (profile?.skipBackSeconds ?? 10) * 1000;
  const ahead = (profile?.skipForwardSeconds ?? 10) * 1000;
  const playing = c.phase === "playing";
  const awake = playing && !c.paused;
  // The menu and a pending position hold only while playing; left over, they would hold the
  // controls and Back on the next title or the failure card.
  if (menu && !playing) setMenu(false);
  if (target !== undefined && !playing) setTarget(undefined);
  useEffect(() => {
    keepAwake(awake);
    return () => keepAwake(false);
  }, [awake]);

  /** A skip pauses on a pending position, which further skips move on from. */
  const scrub = (by: number) => {
    if (!playing || menu) return;
    if (target === undefined) {
      resumes.current = !c.paused;
      if (resumes.current) c.togglePlay();
    }
    const end = c.durationMs;
    setTarget((t) => {
      const next = (t ?? c.positionMs) + by;
      return Math.max(0, end === undefined ? next : Math.min(end, next));
    });
  };
  const commit = () => {
    if (!playing || menu) return;
    if (target === undefined) c.togglePlay();
    else c.seek(target);
    setTarget(undefined);
  };

  const upNext = c.phase === "up-next" ? c.upNext : undefined;
  const playNext = useCallback(() => void c.playNext(), [c]);

  useCommand("back", () => {
    if (upNext) leave();
    else if (menu) {
      setMenu(false);
      setFocus(SUBTITLES);
    } else if (target !== undefined) {
      setTarget(undefined);
      if (resumes.current) c.togglePlay();
    } else if ([SUBTITLES, NEXT, SKIP].includes(getCurrentFocusKey())) setFocus(BAR);
    else leave();
  });
  useCommand("play", () => (upNext ? playNext() : commit()));
  useCommand("rewind", () => scrub(-behind));
  useCommand("forward", () => scrub(ahead));
  // Y means nothing here; passed on, the Shell would close the player for Search.
  useCommand("search", () => {});

  const pick = (choice: SubtitleChoice) => {
    setMenu(false);
    setFocus(SUBTITLES);
    void c.selectSubtitles(choice);
  };

  const controls = shown || menu || target !== undefined || c.paused;
  // Out of the way of a pending position and the subtitle menu.
  const segment = playing && target === undefined && !menu ? c.segment : undefined;
  const segmentId = segment?.id;
  // The Shell's notice keeps focus until dismissed; these effects run again as it goes.
  const noticed = useSyncExternalStore(
    (l) => model.subscribe(l),
    () => model.notice !== undefined,
  );
  const stream = c.stream;
  // The bar takes focus as the controls first appear, so Left and Right skip at once; before the
  // effects below, so a Skip control showing as a notice goes still wins.
  const drawn = playing && !!stream;
  const seated = useRef(false);
  useEffect(() => {
    if (!drawn) seated.current = false;
    else if (!noticed && !seated.current) {
      seated.current = true;
      setFocus(BAR);
    }
  }, [drawn, noticed]);
  // A Skip control takes focus as it shows; gone, focus goes back to the bar.
  useEffect(() => {
    if (noticed) return;
    if (segmentId) setFocus(SKIP);
    else if (getCurrentFocusKey() === SKIP) setFocus(BAR);
  }, [segmentId, noticed]);
  // Hidden, Left and Right skip again.
  useEffect(() => {
    if (!noticed && !controls && !segmentId) setFocus(BAR);
  }, [controls, segmentId, noticed]);
  useReady(playing && rolling && "player");

  return (
    <div className="player">
      <video
        ref={video}
        className={"player-video" + (controls && playing ? " lifted" : "")}
        playsInline
        disablePictureInPicture
      />
      {c.phase === "starting" || (playing && !rolling && !c.paused) ? (
        <div className="player-center">Loading…</div>
      ) : null}
      {playing && stream ? (
        <div className={"player-overlay" + (controls ? "" : " hidden")}>
          <div className="player-scrim" />
          <FocusGroup className="player-controls" boundary>
            {menu ? (
              <SubtitleMenu
                choice={c.subtitle}
                rows={c.subtitleTracks.map((t) => ({
                  key: t.id,
                  title: subtitleLabel(t),
                  detail: /sdh/i.test(t.title ?? "") ? "Includes sound cues" : undefined,
                }))}
                pick={pick}
              />
            ) : null}
            {target === undefined ? (
              <div className="player-head">
                <div className="player-titles">
                  <div className="player-title">
                    <span className="player-name">{c.title}</span>
                    {c.paused ? <span className="player-tag">Paused</span> : null}
                  </div>
                  {c.line ? <div className="player-line">{c.line}</div> : null}
                </div>
                <div className="player-buttons">
                  <Button
                    title="Subtitles"
                    icon="captions"
                    focusKey={SUBTITLES}
                    className="player-button"
                    onPress={() => setMenu(true)}
                  />
                  {c.hasNext ? (
                    <Button
                      title="Next"
                      icon="skip-forward"
                      focusKey={NEXT}
                      className="player-button"
                      onPress={() => void c.skipToNext()}
                    />
                  ) : null}
                </div>
              </div>
            ) : null}
            <SeekBar
              c={c}
              on={controls}
              durationMs={c.durationMs}
              targetMs={target}
              paused={c.paused}
              onSkip={(dir) => scrub(dir < 0 ? -behind : ahead)}
              onPress={commit}
              canLeave={!menu && target === undefined}
              onDown={segment ? () => setFocus(SKIP) : undefined}
            />
          </FocusGroup>
        </div>
      ) : null}
      {segment ? (
        <SkipButton
          segment={segment}
          onPress={() => c.skipSegment()}
          onSkip={(dir) => scrub(dir < 0 ? -behind : ahead)}
        />
      ) : null}
      {upNext ? (
        <UpNextCard
          title={upNext.title}
          line={upNext.line}
          autoplay={autoplay}
          onAutoplay={autoplayOn}
          play={playNext}
          cancel={leave}
          noticed={noticed}
        />
      ) : null}
      {c.phase === "failed" ? (
        <div className="player-card" role="alert">
          <p>{c.error}</p>
          <FocusGroup autoFocus={!noticed} boundary>
            <Button title="Back" icon="chevron-left" onPress={leave} />
          </FocusGroup>
        </div>
      ) : null}
    </div>
  );
}

/**
 * The position and length, the pending position marked; Left and Right skip, A plays. It follows
 * the video as it plays only while on.
 */
function SeekBar(p: {
  c: PlayerController;
  on: boolean;
  durationMs?: number;
  targetMs?: number;
  paused: boolean;
  onSkip(dir: number): void;
  onPress(): void;
  /** Up may move to the buttons. */
  canLeave: boolean;
  /** Down moves to the Skip control while one shows. */
  onDown?: () => void;
}) {
  const positionMs = usePosition(p.c, p.on);
  // The handlers read the props at the press, so redrawing as the video plays hands the
  // focusable no new ones, which would reset its layout.
  const props = useRef(p);
  useEffect(() => {
    props.current = p;
  });
  const onEnterPress = useCallback(() => props.current.onPress(), []);
  const onArrowPress = useCallback((direction: string) => {
    const q = props.current;
    if (direction === "left" || direction === "right") {
      q.onSkip(direction === "left" ? -1 : 1);
      return false;
    }
    if (direction === "down") q.onDown?.();
    return direction === "up" && q.canLeave;
  }, []);
  const { ref, focused } = useFocusable<object, HTMLDivElement>({
    focusKey: BAR,
    onEnterPress,
    onArrowPress,
  });
  const length = p.durationMs ?? 0;
  const at = p.targetMs ?? positionMs;
  const pct = (ms: number) =>
    length > 0 ? `${Math.min(100, Math.max(0, (ms / length) * 100))}%` : "0%";
  return (
    <div
      ref={ref}
      tabIndex={-1}
      className={"player-bar" + (focused ? " focused" : "")}
      role="slider"
      aria-label="Position"
      aria-valuemin={0}
      aria-valuemax={Math.round(length / 1000)}
      aria-valuenow={Math.round(at / 1000)}
      aria-valuetext={`${clock(at / 1000)} of ${clock(length / 1000)}`}
    >
      <div className="player-track">
        <div className="player-fill" style={{ width: pct(positionMs) }} />
        <div
          className={"player-thumb" + (p.targetMs === undefined ? "" : " pending")}
          style={{ left: pct(at) }}
        />
      </div>
      <div className="player-times">
        <span>{clock(at / 1000)}</span>
        <Icon name={p.paused ? "play" : "pause"} size={40} />
        <span>{`-${clock(Math.max(0, length - at) / 1000)}`}</span>
      </div>
    </div>
  );
}

/** Skip Intro or Skip Credits: A skips it, Left and Right skip as on the bar, Up and Down go to it. */
function SkipButton(p: { segment: Segment; onPress(): void; onSkip(dir: number): void }) {
  const { ref, focused } = useFocusable<object, HTMLDivElement>({
    focusKey: SKIP,
    onEnterPress: () => p.onPress(),
    onArrowPress: (direction) => {
      if (direction === "left" || direction === "right") p.onSkip(direction === "left" ? -1 : 1);
      else setFocus(BAR);
      return false;
    },
  });
  return (
    <div
      ref={ref}
      tabIndex={-1}
      role="button"
      className={"btn player-skip" + (focused ? " focused" : "")}
      onClick={p.onPress}
    >
      <span>{SKIP_LABEL[p.segment.kind]}</span>
    </div>
  );
}

/** What plays next, counting down while autoplay is on; Play now, Cancel and the Autoplay switch. */
function UpNextCard(p: {
  title: string;
  /** Its place in the playlist or collection. */
  line?: string;
  autoplay: boolean;
  onAutoplay(on: boolean): void;
  play(): void;
  cancel(): void;
  noticed: boolean;
}) {
  const { autoplay, play } = p;
  const [left, restart] = useCountdown(autoplay, play, true);
  return (
    <div className="player-next" role="dialog" aria-label={NEXT_UP}>
      <div className="player-next-title">{`${NEXT_UP}: ${p.title}`}</div>
      {p.line ? <div className="player-next-line">{p.line}</div> : null}
      {autoplay ? <div className="player-next-line">{`Plays in ${left}s`}</div> : null}
      <FocusGroup className="player-next-row" autoFocus={!p.noticed} boundary>
        <Button title="Play now" onPress={play} />
        <Button title="Cancel" onPress={p.cancel} />
        <Button
          title={autoplay ? "Autoplay: On" : "Autoplay: Off"}
          onPress={() => {
            restart();
            p.onAutoplay(!autoplay);
          }}
        />
      </FocusGroup>
    </div>
  );
}

function SubtitleMenu(p: {
  choice: SubtitleChoice;
  rows: { key: string; title: string; detail?: string }[];
  pick(choice: SubtitleChoice): void;
}) {
  const rows = [
    { key: "off", title: "Off" },
    {
      key: "forced",
      title: "Only for non-English",
      detail: "Shows the forced track when another language is spoken",
    },
    ...p.rows,
  ];
  const checked = rows.some((r) => r.key === p.choice) ? p.choice : "off";
  return (
    <FocusGroup className="player-menu" boundary>
      {rows.map((r) => (
        <Button
          key={r.key}
          className="player-option"
          label={r.title}
          checked={r.key === p.choice}
          autoFocus={r.key === checked}
          onPress={() => p.pick(r.key)}
        >
          <span className="player-check">{r.key === p.choice ? <Icon name="check" /> : null}</span>
          <span className="player-option-text">
            <span>{r.title}</span>
            {r.detail ? <span className="player-option-detail">{r.detail}</span> : null}
          </span>
        </Button>
      ))}
    </FocusGroup>
  );
}
