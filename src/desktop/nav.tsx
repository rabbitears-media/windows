import { createContext, useContext } from "react";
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
