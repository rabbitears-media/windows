export type ShellAction =
  "search" | "back" | "forward" | "refresh" | "shortcuts" | "home" | "movies" | "tv";

/** Ctrl and a number opens a section, in the Mac's order. */
const NUMBERED: Record<string, ShellAction> = { "1": "home", "2": "movies", "3": "tv" };

/** What a key does across the window; `editing` while a text field holds focus, where Backspace edits. */
export function shellAction(e: KeyboardEvent, editing: boolean): ShellAction | undefined {
  if (e.ctrlKey && !e.altKey) {
    const k = e.key.toLowerCase();
    if (k === "f") return "search";
    if (k === "r") return "refresh";
    return NUMBERED[k];
  }
  if (e.altKey)
    return e.key === "ArrowLeft" ? "back" : e.key === "ArrowRight" ? "forward" : undefined;
  if (editing) return undefined;
  if (e.key === "Backspace") return "back";
  if (e.key === "?") return "shortcuts";
  return undefined;
}

/** Whether the element takes typed text, so Backspace and the letters are its own. */
export const isEditing = (el: Element | null) =>
  !!el &&
  (el instanceof HTMLTextAreaElement ||
    (el instanceof HTMLInputElement &&
      !["button", "checkbox", "radio", "range"].includes(el.type)) ||
    (el as HTMLElement).isContentEditable);
