// The video player, filling the window as the Mac's: the picture, and over
// it while the mouse moves, a key is pressed or it is paused, Back and the
// title, skip back, play and skip forward, the scrub bar, volume, the stream's
// quality, Subtitles, Next while a title follows, and full screen. In an intro
// or credits, Skip Intro or Skip Credits shows whether or not the rest does.
// The keys are the Mac's; the media keys and Windows' media controls drive it
// through the Media Session API. At the end, unless it plays alone, a card
// offers what plays next.
import { NEXT_UP } from "@rabbit-ears/core/copy";
import { clock, join } from "@rabbit-ears/core/format";
import { pillText } from "@rabbit-ears/core/quality";
import { SKIP_LABEL } from "@rabbit-ears/core/segments";
import {
  Captions,
  Check,
  ChevronLeft,
  Maximize2,
  Minimize2,
  Pause,
  Play,
  RotateCcw,
  RotateCw,
  SkipForward,
  Volume1,
  Volume2,
  VolumeX,
} from "lucide-static";
import { useCallback, useEffect, useReducer, useRef, useState } from "react";
import { subtitleLabel } from "../../shared/app/detail";
import { PlayerController, type SubtitleChoice } from "../../shared/player/controller";
import { usePosition } from "../../shared/player/position";
import { closeWithWindow } from "../../shared/platform/host";
import { serverImage } from "../../shared/ui/image";
import { useModel } from "../../shared/ui/model-context";
import { controllerOptions, useAutoplay, useCountdown, useRolling } from "../../shared/ui/player";
import { useReady } from "../../shared/ui/ready";
import { useNav } from "../nav";
import type { Params } from "../routes";
import { Svg } from "../ui";
import { nextSubtitle, playerAction, wireMediaSession } from "./player-keys";

/** The controls hide this long after the mouse last moved, while playing. */
const IDLE_MS = 3000;

export function PlayerPage({ params }: { params: Params }) {
  const model = useModel();
  const nav = useNav();
  const video = useRef<HTMLVideoElement>(null);
  const page = useRef<HTMLDivElement>(null);
  const [c] = useState(() => new PlayerController(controllerOptions(model, params, false)));
  const [, redraw] = useReducer((n: number) => n + 1, 0);
  const [active, setActive] = useState(true);
  const [menu, setMenu] = useState(false);
  const [scrubbing, setScrubbing] = useState(false);
  const [full, setFull] = useState(false);
  const [volume, setVolume] = useState(1);
  const [muted, setMuted] = useState(false);
  const [autoplay, autoplayOn] = useAutoplay(model);
  const idle = useRef<ReturnType<typeof setTimeout>>(undefined);
  // A tap on the picture while the controls are hidden only brings them back.
  const revealOnly = useRef(false);
  const subtitles = useRef<HTMLButtonElement>(null);

  useEffect(() => {
    const off = c.subscribe(redraw);
    const kept = closeWithWindow(() => c.close());
    void c.open(video.current!);
    return () => {
      off();
      // The session's end, as Back begins it, outlasts the page; the window's close waits for it.
      void c.close().finally(kept);
    };
  }, [c]);

  const hideSoon = useCallback(() => {
    clearTimeout(idle.current);
    idle.current = setTimeout(() => setActive(false), IDLE_MS);
  }, []);
  const wake = useCallback(() => {
    setActive(true);
    hideSoon();
  }, [hideSoon]);
  useEffect(() => () => clearTimeout(idle.current), []);

  const leave = useCallback(() => {
    if (document.fullscreenElement) void document.exitFullscreen().catch(() => {});
    void c.close();
    nav.back();
  }, [c, nav]);
  const ended = c.ended;
  useEffect(() => {
    if (ended) leave();
  }, [ended, leave]);
  const notice = c.notice;
  useEffect(() => {
    if (notice === undefined) return;
    leave();
    model.tell(notice);
  }, [notice, leave, model]);

  useEffect(() => {
    const on = () => setFull(!!document.fullscreenElement);
    document.addEventListener("fullscreenchange", on);
    return () => document.removeEventListener("fullscreenchange", on);
  }, []);
  const toggleFull = useCallback(() => {
    if (document.fullscreenElement) void document.exitFullscreen().catch(() => {});
    else void page.current?.requestFullscreen?.().catch(() => {});
  }, []);

  const profile = model.profile;
  const behind = (profile?.skipBackSeconds ?? 10) * 1000;
  const ahead = (profile?.skipForwardSeconds ?? 10) * 1000;
  const playing = c.phase === "playing";
  // The menu shows only while playing; one left open would hold the controls and Escape after.
  if (menu && !playing) setMenu(false);

  /** Moves by ms, playing or paused as it was. */
  const skip = useCallback(
    (by: number) => {
      if (c.phase !== "playing") return;
      c.seek(c.positionMs + by, c.paused);
      wake();
    },
    [c, wake],
  );
  const toggle = useCallback(() => {
    c.togglePlay();
    wake();
  }, [c, wake]);
  const setLevel = (v: number) => {
    const el = video.current;
    if (!el) return;
    el.volume = v;
    el.muted = v === 0;
    setVolume(v);
    setMuted(v === 0);
  };
  const nudge = useCallback((by: number) => {
    const el = video.current;
    if (!el) return;
    const v = Math.round(Math.min(1, Math.max(0, el.volume + by)) * 20) / 20;
    el.volume = v;
    if (v === 0) el.muted = true;
    else if (by > 0) el.muted = false;
    setVolume(v);
    setMuted(el.muted);
  }, []);
  const toggleMute = useCallback(() => {
    const el = video.current;
    if (!el) return;
    el.muted = !el.muted;
    // An unmute at no volume, as the slider dragged to its start leaves, plays at a step.
    if (!el.muted && el.volume === 0) el.volume = 0.1;
    setVolume(el.volume);
    setMuted(el.muted);
  }, []);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      // Any key shows the controls, and does what it does as well.
      wake();
      const action = playerAction(e);
      // Up next leaves every key but Escape to its controls.
      if (!action || (c.phase === "up-next" && action !== "escape")) return;
      // A focused control keeps its own keys: Space presses a button, the volume and the menu take
      // the arrows.
      const t = e.target;
      if (e.key === " " && t instanceof HTMLButtonElement) return;
      const own =
        t instanceof HTMLInputElement || (t instanceof Element && t.closest("[role=menu]"));
      if (own && e.key.startsWith("Arrow")) return;
      e.preventDefault();
      e.stopPropagation();
      if (action === "escape") {
        if (document.fullscreenElement) void document.exitFullscreen().catch(() => {});
        else if (menu) {
          setMenu(false);
          subtitles.current?.focus();
        } else leave();
        return;
      }
      ({
        toggle,
        back: () => skip(-behind),
        forward: () => skip(ahead),
        louder: () => nudge(0.1),
        quieter: () => nudge(-0.1),
        fullscreen: toggleFull,
        mute: toggleMute,
        segment: () => c.skipSegment(),
        subtitles: () =>
          void c.selectSubtitles(
            nextSubtitle(
              c.subtitle,
              c.subtitleTracks.map((t) => t.id),
            ),
          ),
      })[action]();
    };
    window.addEventListener("keydown", onKey, true);
    return () => window.removeEventListener("keydown", onKey, true);
  }, [c, menu, leave, wake, toggle, skip, behind, ahead, nudge, toggleFull, toggleMute]);

  const title = c.title;
  const hasNext = c.hasNext;
  const poster = c.poster;
  // The system fetches the artwork itself, which the shell's image filter may not see to give the
  // token, so the poster is read with the token here and handed over as an object URL.
  const [art, setArt] = useState<{ poster: string; src: string }>();
  useEffect(() => {
    const url = model.url(poster);
    if (!url || !poster) return;
    let live = true;
    serverImage(url, model.fetch, model.bearer)
      .then((src) => live && setArt({ poster, src }))
      .catch(() => {});
    return () => {
      live = false;
    };
  }, [model, poster]);
  const artwork = art && art.poster === poster ? art.src : undefined;
  useEffect(() => {
    const session = navigator.mediaSession;
    if (!session || !title) return;
    return wireMediaSession(
      session,
      title,
      c.line,
      {
        play: () => c.paused && c.togglePlay(),
        pause: () => !c.paused && c.togglePlay(),
        back: () => skip(-behind),
        forward: () => skip(ahead),
        seekTo: (ms) => c.seek(ms, c.paused),
        ...(hasNext && { next: () => void c.skipToNext() }),
      },
      artwork,
    );
  }, [c, title, skip, behind, ahead, hasNext, artwork]);
  // The system runs the clock on from the rate, so only the moments that move it are reported.
  useEffect(() => {
    const session = navigator.mediaSession;
    if (!session || !title) return;
    const report = () => {
      const ms = c.durationMs;
      if (!ms) return;
      session.setPositionState({
        duration: ms / 1000,
        position: Math.min(c.positionMs, ms) / 1000,
        playbackRate: video.current?.playbackRate ?? 1,
      });
    };
    report();
    const off = c.subscribe(report);
    return () => {
      off();
      session.setPositionState();
    };
  }, [c, title]);
  const paused = c.paused;
  useEffect(() => {
    const session = navigator.mediaSession;
    if (session && playing) session.playbackState = paused ? "paused" : "playing";
  }, [paused, playing]);

  // Counted from when the picture starts, not from while it loads.
  const rolling = useRolling(c, hideSoon);

  const pick = (choice: SubtitleChoice) => {
    setMenu(false);
    subtitles.current?.focus();
    void c.selectSubtitles(choice);
  };

  const upNext = c.phase === "up-next" ? c.upNext : undefined;
  const playNext = useCallback(() => void c.playNext(), [c]);

  // A scrub held still sends no activity, so it holds the controls.
  const shown = active || menu || paused || scrubbing;
  const overlay = useRef<HTMLDivElement>(null);
  // Hidden, the controls are inert, and the one with focus lets go of it, so no key presses a
  // control it cannot see.
  useEffect(() => {
    const el = document.activeElement;
    if (!shown && el instanceof HTMLElement && overlay.current?.contains(el)) el.blur();
  }, [shown]);
  useReady(playing && rolling && "player");
  const stream = c.stream;
  const pill = stream && pillText(stream, c.level);
  const length = c.durationMs ?? 0;

  return (
    <div
      ref={page}
      className={"player" + (shown ? "" : " idle")}
      onMouseMove={wake}
      onPointerDown={(e) => {
        revealOnly.current = e.pointerType === "touch" && !shown;
        wake();
      }}
    >
      <video
        ref={video}
        className="player-video"
        playsInline
        disablePictureInPicture
        onClick={() => !revealOnly.current && toggle()}
        onDoubleClick={toggleFull}
      />
      {c.phase === "starting" || (playing && !rolling && !paused) ? (
        <div className="player-center" aria-live="polite">
          Loading…
        </div>
      ) : null}
      {c.phase !== "failed" ? (
        <div ref={overlay} className={"player-overlay" + (shown ? "" : " hidden")} inert={!shown}>
          <div className="player-top">
            <button className="player-icon" aria-label="Back" onClick={leave}>
              <Svg svg={ChevronLeft} size={22} />
            </button>
            <div className="player-titles">
              <div className="player-title">{title}</div>
              {c.line ? <div className="player-line">{c.line}</div> : null}
            </div>
          </div>
          {playing && stream ? (
            <>
              <div className="player-middle">
                <button
                  className="player-icon skip"
                  aria-label={`Back ${behind / 1000} seconds`}
                  onClick={() => skip(-behind)}
                >
                  <Svg svg={RotateCcw} size={30} />
                  <span>{behind / 1000}</span>
                </button>
                <button
                  className="player-icon big"
                  aria-label={paused ? "Play" : "Pause"}
                  onClick={toggle}
                >
                  <Svg svg={paused ? Play : Pause} size={30} />
                </button>
                <button
                  className="player-icon skip"
                  aria-label={`Forward ${ahead / 1000} seconds`}
                  onClick={() => skip(ahead)}
                >
                  <Svg svg={RotateCw} size={30} />
                  <span>{ahead / 1000}</span>
                </button>
              </div>
              <div className="player-bottom">
                <div className="player-scrub">
                  <ScrubBar
                    c={c}
                    on={shown}
                    durationMs={length}
                    onDragging={setScrubbing}
                    onSeek={(ms) => {
                      c.seek(ms, c.paused);
                      wake();
                    }}
                  />
                </div>
                <div className="player-row">
                  <div className="player-volume">
                    <button
                      className="player-icon"
                      aria-label={muted ? "Unmute" : "Mute"}
                      onClick={toggleMute}
                    >
                      <Svg
                        svg={muted || volume === 0 ? VolumeX : volume < 0.5 ? Volume1 : Volume2}
                        size={20}
                      />
                    </button>
                    <input
                      type="range"
                      aria-label="Volume"
                      min={0}
                      max={1}
                      step={0.05}
                      value={muted ? 0 : volume}
                      onChange={(e) => setLevel(Number(e.target.value))}
                    />
                  </div>
                  {pill ? (
                    <div className={"player-pill" + (pill.ok ? " ok" : "")} aria-label={pill.aria}>
                      {join(
                        [pill.res, pill.hdr].filter(Boolean).join(" "),
                        pill.label,
                        pill.bitrate,
                      )}
                    </div>
                  ) : (
                    <span />
                  )}
                  <div className="player-end">
                    <div className="player-menu-anchor">
                      <button
                        ref={subtitles}
                        className="player-icon"
                        aria-label="Subtitles"
                        aria-haspopup="menu"
                        aria-expanded={menu}
                        onClick={() => setMenu(!menu)}
                      >
                        <Svg svg={Captions} size={20} />
                      </button>
                      {menu ? (
                        <SubtitleMenu
                          choice={c.subtitle}
                          rows={c.subtitleTracks.map((t) => ({
                            key: t.id,
                            title: subtitleLabel(t),
                          }))}
                          pick={pick}
                          close={() => setMenu(false)}
                        />
                      ) : null}
                    </div>
                    {hasNext ? (
                      <button
                        className="player-icon"
                        aria-label="Next"
                        onClick={() => void c.skipToNext()}
                      >
                        <Svg svg={SkipForward} size={20} />
                      </button>
                    ) : null}
                    <button
                      className="player-icon"
                      aria-label={full ? "Exit full screen" : "Full screen"}
                      onClick={toggleFull}
                    >
                      <Svg svg={full ? Minimize2 : Maximize2} size={20} />
                    </button>
                  </div>
                </div>
              </div>
            </>
          ) : null}
        </div>
      ) : (
        <div className="player-card" role="alert">
          <p>{c.error}</p>
          <button autoFocus onClick={leave}>
            Back
          </button>
        </div>
      )}
      {playing && c.segment ? (
        <button className="player-skip" onClick={() => c.skipSegment()}>
          {SKIP_LABEL[c.segment.kind]}
        </button>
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
  const [left, restart] = useCountdown(autoplay, play);
  return (
    <div className="player-next" role="dialog" aria-label={NEXT_UP}>
      <div className="player-next-title">{`${NEXT_UP}: ${p.title}`}</div>
      {p.line ? <div className="player-next-line">{p.line}</div> : null}
      {autoplay ? <div className="player-next-line">{`Plays in ${left}s`}</div> : null}
      <div className="player-next-row">
        <button className="primary" autoFocus onClick={play}>
          Play now
        </button>
        <button className="secondary" onClick={p.cancel}>
          Cancel
        </button>
        <label className="player-next-autoplay">
          <input
            type="checkbox"
            checked={autoplay}
            onChange={(e) => {
              restart();
              p.onAutoplay(e.target.checked);
            }}
          />
          Autoplay
        </label>
      </div>
    </div>
  );
}

/**
 * The position along the video between the time played and the time left, following the video as
 * it plays only while on; a press or drag seeks where it lets go, a hover names the time there.
 */
function ScrubBar(p: {
  c: PlayerController;
  on: boolean;
  durationMs: number;
  onDragging: (on: boolean) => void;
  onSeek: (ms: number) => void;
}) {
  const positionMs = usePosition(p.c, p.on);
  const track = useRef<HTMLDivElement>(null);
  const [drag, setDrag] = useState<number>();
  const [hover, setHover] = useState<number>();
  const msAt = (x: number) => {
    const r = track.current!.getBoundingClientRect();
    return r.width > 0 ? Math.min(1, Math.max(0, (x - r.left) / r.width)) * p.durationMs : 0;
  };
  const pct = (ms: number) =>
    p.durationMs > 0 ? `${Math.min(100, Math.max(0, (ms / p.durationMs) * 100))}%` : "0%";
  const shown = drag ?? positionMs;
  const dragging = drag !== undefined;
  const { onDragging } = p;
  useEffect(() => {
    onDragging(dragging);
  }, [dragging, onDragging]);
  return (
    <>
      <span className="time">{clock(shown / 1000)}</span>
      <div
        ref={track}
        className={"scrub" + (drag !== undefined ? " dragging" : "")}
        role="slider"
        tabIndex={0}
        aria-label="Seek"
        aria-valuemin={0}
        aria-valuemax={Math.round(p.durationMs / 1000)}
        aria-valuenow={Math.round(shown / 1000)}
        aria-valuetext={clock(shown / 1000)}
        onPointerDown={(e) => {
          e.currentTarget.setPointerCapture?.(e.pointerId);
          setDrag(msAt(e.clientX));
        }}
        onPointerMove={(e) => {
          const ms = msAt(e.clientX);
          setHover(ms);
          if (drag !== undefined) setDrag(ms);
        }}
        onPointerUp={(e) => {
          if (drag === undefined) return;
          p.onSeek(msAt(e.clientX));
          setDrag(undefined);
        }}
        onPointerCancel={() => setDrag(undefined)}
        onPointerLeave={() => setHover(undefined)}
      >
        <div className="scrub-track">
          <div className="scrub-fill" style={{ width: pct(shown) }} />
          <div className="scrub-thumb" style={{ left: pct(shown) }} />
        </div>
        {hover !== undefined && p.durationMs > 0 ? (
          <div className="scrub-time" style={{ left: pct(hover) }}>
            {clock(hover / 1000)}
          </div>
        ) : null}
      </div>
      <span className="time">{`-${clock(Math.max(0, p.durationMs - shown) / 1000)}`}</span>
    </>
  );
}

function SubtitleMenu(p: {
  choice: SubtitleChoice;
  rows: { key: string; title: string }[];
  pick(choice: SubtitleChoice): void;
  close(): void;
}) {
  const box = useRef<HTMLDivElement>(null);
  const close = useRef(p.close);
  useEffect(() => {
    close.current = p.close;
  });
  const rows = [
    { key: "off", title: "Off" },
    { key: "forced", title: "Only for non-English" },
    ...p.rows,
  ];
  // Opened, the checked choice takes focus; a press outside the menu and its button closes it.
  useEffect(() => {
    const menu = box.current;
    (
      menu?.querySelector<HTMLButtonElement>("[aria-checked=true]") ??
      menu?.querySelector<HTMLButtonElement>("button")
    )?.focus();
    const away = (e: PointerEvent) => {
      if (!menu?.parentElement?.contains(e.target as Node)) close.current();
    };
    window.addEventListener("pointerdown", away);
    return () => window.removeEventListener("pointerdown", away);
  }, []);
  return (
    <div
      className="player-menu"
      role="menu"
      aria-label="Subtitles"
      ref={box}
      onKeyDown={(e) => {
        const by = e.key === "ArrowDown" ? 1 : e.key === "ArrowUp" ? -1 : 0;
        if (!by) return;
        e.preventDefault();
        const items = [...e.currentTarget.querySelectorAll("button")];
        const at = items.indexOf(document.activeElement as HTMLButtonElement);
        items[(at + by + items.length) % items.length]?.focus();
      }}
    >
      {rows.map((r) => (
        <button
          key={r.key}
          role="menuitemradio"
          aria-checked={r.key === p.choice}
          onClick={() => p.pick(r.key)}
        >
          <span className="check">{r.key === p.choice ? <Svg svg={Check} size={14} /> : null}</span>
          {r.title}
        </button>
      ))}
    </div>
  );
}
