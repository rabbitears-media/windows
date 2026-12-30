// The controller's commands and the screen stack. Back pops the top screen,
// and on the first screen leaves the app; a screen may take a command first.
import { createContext, useContext, useEffect, useRef, type ReactNode } from "react";
import { exitApp, onShellBack } from "../shared/platform/host";
import { useShown } from "../shared/ui/shown";
import { commandOf, type Command } from "./keys";

type Handler = () => boolean | void;
const handlers: { command: Command; run: React.RefObject<Handler> }[] = [];

/**
 * Runs fn on command while the calling screen shows; the newest screen's
 * handler goes first, and returning false passes the command on, as a screen
 * kept hidden under another does.
 */
export function useCommand(command: Command, fn: Handler) {
  const shown = useShown();
  const run = useRef(fn);
  useEffect(() => {
    run.current = shown ? fn : () => false;
  });
  useEffect(() => {
    const entry = { command, run };
    handlers.push(entry);
    return () => {
      handlers.splice(handlers.indexOf(entry), 1);
    };
  }, [command]);
}

/** Gives command to the newest handler that takes it; Back that none takes leaves the app. */
export function dispatch(command: Command): boolean {
  for (let i = handlers.length - 1; i >= 0; i--) {
    const h = handlers[i];
    if (h.command === command && h.run.current() !== false) return true;
  }
  if (command === "back") exitApp();
  return false;
}

/**
 * The controller's B can reach the page twice, as an Escape key and as the
 * system's Back request the shell passes on; a second Back this soon after one
 * is the same press.
 */
const SAME_PRESS_MS = 300;
let lastBack = 0;

/** Records a Back press a control took for itself, as a text field closing, so its second arrival is the same press. */
export function swallowBack() {
  lastBack = performance.now();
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
      dispatch(command);
    };
    const onKey = (e: KeyboardEvent) => {
      const command = commandOf(e);
      if (!command) return;
      e.preventDefault();
      give(command);
    };
    window.addEventListener("keydown", onKey);
    onShellBack(() => give("back"));
    return () => window.removeEventListener("keydown", onKey);
  }, []);
}

export type Params = Record<string, string>;

export interface Nav {
  push(route: string, params?: Params): void;
  pop(): void;
  /** Shows tab, closing every pushed screen. */
  tab(key: string): void;
}

export const NavContext = createContext<Nav | undefined>(undefined);

export function useNav(): Nav {
  const nav = useContext(NavContext);
  if (!nav) throw new Error("useNav outside the shell");
  return nav;
}

export function NavProvider({ nav, children }: { nav: Nav; children: ReactNode }) {
  return <NavContext.Provider value={nav}>{children}</NavContext.Provider>;
}
