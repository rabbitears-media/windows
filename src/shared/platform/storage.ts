import type { Storage } from "../app/model";

/** Strings kept in the page's localStorage, which the shell's WebView2 keeps in the app's own data. */
export function localStore(prefix = "rabbit-ears."): Storage {
  return {
    get: (key) => localStorage.getItem(prefix + key) ?? undefined,
    set: (key, value) =>
      value === undefined
        ? localStorage.removeItem(prefix + key)
        : localStorage.setItem(prefix + key, value),
  };
}
