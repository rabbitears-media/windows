// The sidebar's pages and the pages pushed over them, by name.
import type { ComponentType } from "react";
import { DetailPage, SeasonPage } from "./screens/detail";
import { HomePage } from "./screens/home";
import { LibraryPage } from "./screens/library";
import { PlayerPage } from "./screens/player";
import { SearchPage } from "./screens/search";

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
  { key: "home", title: "Home", icon: "house", page: HomePage },
  { key: "tv", title: "TV", library: "tv", icon: "tv", page: LibraryPage },
  { key: "movies", title: "Movies", library: "movies", icon: "film", page: LibraryPage },
];

/** Pages pushed over a section by name; params carry ids as canonical strings. */
export const ROUTES: Record<string, Page> = {
  search: SearchPage,
  detail: DetailPage,
  season: SeasonPage,
  player: PlayerPage,
};

/** A route that fills the window, over the sidebar and toolbar. */
export const FULL_WINDOW = new Set(["player"]);
