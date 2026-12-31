// The video player: the picture with its subtitles, and over it, while the
// controller is in use, the title, seek bar and Subtitles. Left and right skip
// by the profile's amounts, pausing on a pending position A or Play plays from;
// Back closes what is open, then the player, ending the session where it is.
// In an intro or credits, Skip Intro or Skip Credits shows and takes focus, so
// A skips it. At the end, unless it plays alone, a card offers what plays next.
import {
  getCurrentFocusKey,
  setFocus,
  useFocusable,
} from "@noriginmedia/norigin-spatial-navigation";
import { NEXT_UP } from "@rabbit-ears/core/copy";
import { setAutoplay as saveAutoplay } from "@rabbit-ears/core/data";
import { clock, language } from "@rabbit-ears/core/format";
import { SKIP_LABEL, type Segment } from "@rabbit-ears/core/segments";
import { useCallback, useEffect, useReducer, useRef, useState } from "react";
import { deviceSnapshot, hlsLibrarySupported } from "../../shared/player/capabilities";
import { PlayerController, type SubtitleChoice } from "../../shared/player/controller";
import { usePosition } from "../../shared/player/position";
import { keepAwake } from "../../shared/platform/host";
import { Button, FocusGroup } from "../focus";
import { Icon } from "../icon";
import { useModel } from "../model-context";
import { useCommand, useNav, type Params } from "../nav";
import { useReady } from "../ready";
import "../player.css";

/** The controls fade this long after the last press while playing. */
const IDLE_MS = 5000;
const BAR = "player-bar";
const SUBTITLES = "player-subtitles";
const SKIP = "player-skip";
/** How long Up next counts down before it plays, with the profile's autoplay on. */
const COUNTDOWN_S = 10;

const startAt = (p: string | undefined) => {
  const n = p === undefined ? NaN : Number(p);
  return Number.isFinite(n) && n >= 0 ? n : undefined;
};

export function PlayerScreen({ params }: { params: Params }) {
  const model = useModel();
  const nav = useNav();
  const video = useRef<HTMLVideoElement>(null);
  const [c] = useState(
    () =>
      new PlayerController({
        api: model.api,
        base: model.base!,
        profileId: model.profile!.id,
        itemId: params.id,
        positionMs: startAt(params.positionMs),
        editionId: params.edition,
        playlistId: params.playlist,
        index: startAt(params.index),
        collectionId: params.collection,
        snapshot: () => deviceSnapshot(model.base!),
        // Through the device's fetch, which reaches the server whatever its CORS answers.
        fetchText: async (url) => {
          const r = await model.fetch(new Request(url));
          if (!r.ok) throw new Error(`Subtitles answered ${r.status}`);
          return r.text();
        },
        report: (context, e) => model.fail(context, e),
        loadHls: () => import("hls.js").then((m) => m.default),
        hlsViaLibrary: hlsLibrarySupported,
        xbox: /Xbox/i.test(navigator.userAgent),
        askNext: !params.alone,
        skipModes: () => model.profile ?? {},
        played: (title) => model.announce(title),
      }),
  );
  const [, redraw] = useReducer((n: number) => n + 1, 0);
  const [shown, setShown] = useState(true);
  const [target, setTarget] = useState<number>();
  // Whether it was playing when the pending position began: Back plays on only then.
  const resumes = useRef(false);
  const [menu, setMenu] = useState(false);
  const [autoplay, setAutoplay] = useState(model.profile?.autoplay !== false);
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
  const rolling = c.rolling;
  useEffect(() => {
    if (rolling) hideSoon();
  }, [rolling, hideSoon]);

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

  const profile = model.profile;
  const behind = (profile?.skipBackSeconds ?? 10) * 1000;
  const ahead = (profile?.skipForwardSeconds ?? 10) * 1000;
  const playing = c.phase === "playing";
  const awake = playing && !c.paused;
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
  const autoplayOn = (on: boolean) => {
    setAutoplay(on);
    saveAutoplay(model.viewer, on)
      .then((saved) => {
        // The next player reads the profile's.
        if (model.profile) model.profile.autoplay = saved;
      })
      .catch((e) => model.fail("player.autoplay", e, "Couldn’t save Autoplay."));
  };

  useCommand("back", () => {
    if (upNext) leave();
    else if (menu) {
      setMenu(false);
      setFocus(SUBTITLES);
    } else if (target !== undefined) {
      setTarget(undefined);
      if (resumes.current) c.togglePlay();
    } else leave();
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
  // A Skip control takes focus as it shows; gone, focus goes back to the bar.
  useEffect(() => {
    if (segmentId) setFocus(SKIP);
    else if (getCurrentFocusKey() === SKIP) setFocus(BAR);
  }, [segmentId]);
  // Hidden, Left and Right skip again.
  useEffect(() => {
    if (!controls && !segmentId) setFocus(BAR);
  }, [controls, segmentId]);
  useReady(playing && rolling && "player");
  const stream = c.stream;
  // The bar takes focus as the controls first appear, so Left and Right skip at once.
  const drawn = playing && !!stream;
  useEffect(() => {
    if (drawn) setFocus(BAR);
  }, [drawn]);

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
                  title: language(t.language) + (t.title ? ` ${t.title}` : ""),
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
                <Button
                  title="Subtitles"
                  icon="captions"
                  focusKey={SUBTITLES}
                  className="player-button"
                  onPress={() => setMenu(true)}
                />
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
        />
      ) : null}
      {c.phase === "failed" ? (
        <div className="player-card" role="alert">
          <p>{c.error}</p>
          <FocusGroup autoFocus boundary>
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
}) {
  const { autoplay, play } = p;
  const [left, setLeft] = useState(COUNTDOWN_S);
  useEffect(() => {
    if (!autoplay) return;
    const t = setInterval(() => setLeft((n) => n - 1), 1000);
    return () => clearInterval(t);
  }, [autoplay]);
  useEffect(() => {
    if (autoplay && left <= 0) play();
  }, [autoplay, left, play]);
  return (
    <div className="player-next" role="dialog">
      <div className="player-next-title">{`${NEXT_UP}: ${p.title}`}</div>
      {p.line ? <div className="player-next-line">{p.line}</div> : null}
      {autoplay ? <div className="player-next-line">{`Plays in ${Math.max(0, left)}s`}</div> : null}
      <FocusGroup className="player-next-row" autoFocus boundary>
        <Button title="Play now" onPress={play} />
        <Button title="Cancel" onPress={p.cancel} />
        <Button
          title={autoplay ? "Autoplay: On" : "Autoplay: Off"}
          onPress={() => {
            setLeft(COUNTDOWN_S);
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
