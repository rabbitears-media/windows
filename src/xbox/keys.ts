// The keys a controller or media remote sends the page. The shell's WebView2
// turns the controller into key events (gamepad keyboard emulation), which
// carry the Windows virtual-key codes below; a keyboard sends the usual ones.

/** Windows virtual-key codes of the controller's buttons. */
export const GAMEPAD = {
  a: 195,
  b: 196,
  x: 197,
  y: 198,
  dpadUp: 203,
  dpadDown: 204,
  dpadLeft: 205,
  dpadRight: 206,
  menu: 207,
  view: 208,
  stickUp: 211,
  stickDown: 212,
  stickRight: 213,
  stickLeft: 214,
} as const;

/** The spatial navigation library's directions and Enter, by key code. */
export const KEY_MAP = {
  left: [37, GAMEPAD.dpadLeft, GAMEPAD.stickLeft],
  up: [38, GAMEPAD.dpadUp, GAMEPAD.stickUp],
  right: [39, GAMEPAD.dpadRight, GAMEPAD.stickRight],
  down: [40, GAMEPAD.dpadDown, GAMEPAD.stickDown],
  enter: [13, GAMEPAD.a],
};

export type Command = "back" | "play" | "search" | "rewind" | "forward";

/** The command a key gives beyond moving and Enter: B or Escape is Back, Y opens Search, as Xbox apps do. */
export function commandOf(e: Pick<KeyboardEvent, "key" | "keyCode">): Command | undefined {
  switch (e.key) {
    case "Escape":
    case "GamepadB":
    case "BrowserBack":
    case "GoBack":
      return "back";
    case "MediaPlayPause":
    case "MediaPlay":
    case "MediaPause":
      return "play";
    case "GamepadY":
      return "search";
    case "MediaRewind":
    case "MediaTrackPrevious":
    case "GamepadLeftShoulder":
      return "rewind";
    case "MediaFastForward":
    case "MediaTrackNext":
    case "GamepadRightShoulder":
      return "forward";
  }
  switch (e.keyCode) {
    case GAMEPAD.b:
      return "back";
    case GAMEPAD.y:
      return "search";
    case 179:
      return "play";
    case 200:
      return "rewind";
    case 199:
      return "forward";
  }
  return undefined;
}
