import { createContext, useContext, useEffect } from "react";
import type { Params } from "./routes";

export interface Nav {
  push(route: string, params?: Params): void;
  back(): void;
  section(key: string): void;
}

export const NavContext = createContext<Nav | undefined>(undefined);

export function useNav(): Nav {
  const nav = useContext(NavContext);
  if (!nav) throw new Error("useNav outside the shell");
  return nav;
}

/** Where a pushed page names itself in the toolbar. */
export const TitleContext = createContext<(title: string) => void>(() => {});

export function usePageTitle(title: string | undefined) {
  const set = useContext(TitleContext);
  useEffect(() => {
    if (title !== undefined) set(title);
  }, [set, title]);
}
