// The controller's commands and the screen stack. Back pops the top screen,
// and on the first screen is the system's, which suspends the app; a screen
// may take a command first.
import { createContext, useContext, useEffect, useRef, type ReactNode } from "react";
import { onShellBack, shareRoot } from "../shared/platform/host";
import { useShown } from "../shared/ui/shown";
import { commandOf, type Command } from "./keys";

type Handler = () => boolean | void;
type Takes = () => boolean;
const handlers: {
  command: Command;
  run: React.RefObject<Handler>;
  takes: React.RefObject<Takes>;
}[] = [];
const always: Takes = () => true;
const never: Takes = () => false;

/**
 * Runs fn on command while the calling screen shows and takes says it takes
 * the command; the newest screen's handler goes first, and returning false
 * passes the command on, as a screen kept hidden under another does. A Back
 * handler's takes must read only what a render, or a call to updateRoot,
 * follows, as the shell learns from it ahead of the press.
 */
export function useCommand(command: Command, fn: Handler, takes: Takes = always) {
  const shown = useShown();
  const run = useRef(fn);
  const taking = useRef(takes);
  useEffect(() => {
    const entry = { command, run, takes: taking };
    handlers.push(entry);
    return () => {
      handlers.splice(handlers.indexOf(entry), 1);
      updateRoot();
    };
  }, [command]);
  useEffect(() => {
    run.current = fn;
    taking.current = shown ? takes : never;
    updateRoot();
  });
}

/** Gives command to the newest handler that takes it. */
export function dispatch(command: Command): boolean {
  for (let i = handlers.length - 1; i >= 0; i--) {
    const h = handlers[i];
    if (h.command === command && h.takes.current() && h.run.current() !== false) return true;
  }
  return false;
}

/**
 * The controller's B can reach the page twice, as an Escape key and as the
 * system's Back request the shell passes on; a second Back this soon after one
 * is the same press.
 */
const SAME_PRESS_MS = 300;
let lastBack = 0;

/** Set while a Back the page took may still arrive a second time, which must then reach the page. */
let settling: ReturnType<typeof setTimeout> | undefined;
/** What the shell last heard. */
let root: boolean | undefined;

function settle() {
  clearTimeout(settling);
  settling = setTimeout(() => {
    settling = undefined;
    updateRoot();
  }, SAME_PRESS_MS);
  updateRoot();
}

/**
 * Tells the shell whether Back is the system's: when no screen takes it, no
 * text field is open, and no press the page took is still arriving.
 */
export function updateRoot() {
  const on =
    !settling &&
    !(document.activeElement instanceof HTMLInputElement) &&
    !handlers.some((h) => h.command === "back" && h.takes.current());
  if (on === root) return;
  root = on;
  shareRoot(on);
}

/** Records a Back press a control took for itself, as a text field closing, so its second arrival is the same press. */
export function swallowBack() {
  lastBack = performance.now();
  settle();
}

/** Listens for the keys and the shell's Back for as long as the app runs. */
export function useCommands() {
  useEffect(() => {
    const give = (command: Command) => {
      if (command === "back") {
        const now = performance.now();
        if (now - lastBack < SAME_PRESS_MS) return;
        lastBack = now;
      }
      if (dispatch(command) && command === "back") settle();
    };
    const onKey = (e: KeyboardEvent) => {
      const command = commandOf(e);
      if (!command) return;
      e.preventDefault();
      give(command);
    };
    window.addEventListener("keydown", onKey);
    // A text field opening or closing.
    window.addEventListener("focusin", updateRoot);
    window.addEventListener("focusout", updateRoot);
    onShellBack(() => give("back"));
    updateRoot();
    return () => {
      window.removeEventListener("keydown", onKey);
      window.removeEventListener("focusin", updateRoot);
      window.removeEventListener("focusout", updateRoot);
    };
  }, []);
}

export type Params = Record<string, string>;

export interface Nav {
  push(route: string, params?: Params): void;
  pop(): void;
  /** Shows tab, closing every pushed screen. */
  tab(key: string): void;
}

const NavContext = createContext<Nav | undefined>(undefined);

export function useNav(): Nav {
  const nav = useContext(NavContext);
  if (!nav) throw new Error("useNav outside the shell");
  return nav;
}

export function NavProvider({ nav, children }: { nav: Nav; children: ReactNode }) {
  return <NavContext.Provider value={nav}>{children}</NavContext.Provider>;
}
