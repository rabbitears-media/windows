// The player's keys, as the Mac's, and the media keys and Windows' media
// controls, which WebView2 routes through the Media Session API.
export type PlayerAction =
  | "toggle"
  | "back"
  | "forward"
  | "louder"
  | "quieter"
  | "fullscreen"
  | "mute"
  | "subtitles"
  | "segment"
  | "escape";

const KEYS: Record<string, PlayerAction> = {
  " ": "toggle",
  k: "toggle",
  arrowleft: "back",
  j: "back",
  arrowright: "forward",
  l: "forward",
  arrowup: "louder",
  arrowdown: "quieter",
  f: "fullscreen",
  m: "mute",
  c: "subtitles",
  s: "segment",
  escape: "escape",
};

export function playerAction(e: KeyboardEvent): PlayerAction | undefined {
  if (e.ctrlKey || e.altKey || e.metaKey) return undefined;
  return KEYS[e.key.toLowerCase()];
}

/** The subtitle choice after this one: Off, the forced track, then each track, then Off again. */
export function nextSubtitle(choice: string, trackIds: string[]): string {
  const order = ["off", "forced", ...trackIds];
  const at = order.indexOf(choice);
  return at < 0 ? "off" : order[(at + 1) % order.length];
}

export interface MediaHandlers {
  play(): void;
  pause(): void;
  back(): void;
  forward(): void;
  seekTo(ms: number): void;
  /** Plays the title that follows, when one does. */
  next?: () => void;
}

/**
 * Names the title, with its artwork, on the system's media controls and routes
 * their keys. Next track plays the title that follows; with none, and for
 * previous track, they skip as forward and back. Returns the undoing of it.
 */
export function wireMediaSession(
  session: MediaSession,
  title: string,
  line: string,
  h: MediaHandlers,
  artwork?: string,
): () => void {
  if (typeof MediaMetadata !== "undefined")
    session.metadata = new MediaMetadata({
      title,
      ...(line && { artist: line }),
      ...(artwork && { artwork: [{ src: artwork }] }),
    });
  const actions: [MediaSessionAction, MediaSessionActionHandler][] = [
    ["play", () => h.play()],
    ["pause", () => h.pause()],
    ["seekbackward", () => h.back()],
    ["seekforward", () => h.forward()],
    ["previoustrack", () => h.back()],
    ["nexttrack", () => (h.next ?? h.forward)()],
    ["seekto", (d) => d.seekTime !== undefined && h.seekTo(d.seekTime * 1000)],
  ];
  for (const [a, fn] of actions) {
    try {
      session.setActionHandler(a, fn);
    } catch {
      // An action the browser does not know is left out.
    }
  }
  return () => {
    for (const [a] of actions) {
      try {
        session.setActionHandler(a, null);
      } catch {
        // As above.
      }
    }
    session.metadata = null;
  };
}
