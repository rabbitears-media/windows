// The sidebar's pages and the pages pushed over them, by name.
import type { ComponentType } from "react";
import { Placeholder } from "./screens/placeholder";

export type Params = Record<string, string>;
export type Page = ComponentType<{ params: Params }>;

export interface Section {
  key: string;
  title: string;
  /** The library kind the section lists; it shows only when the household has one. */
  library?: string;
  icon: string;
  page: Page;
}

/** The sidebar, in order, as on the Mac. */
export const SECTIONS: Section[] = [
  { key: "home", title: "Home", icon: "house", page: Placeholder },
  { key: "tv", title: "TV", library: "tv", icon: "tv", page: Placeholder },
  { key: "movies", title: "Movies", library: "movies", icon: "film", page: Placeholder },
];

/** Pages pushed over a section by name; params carry ids as canonical strings. */
export const ROUTES: Record<string, Page> = {
  search: Placeholder,
  detail: Placeholder,
  season: Placeholder,
  player: Placeholder,
};
