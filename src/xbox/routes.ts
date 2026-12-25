// Every screen the shell shows, by tab and by pushed route name.
import type { ComponentType } from "react";
import type { Params } from "./nav";
import { DetailScreen, SeasonScreen } from "./screens/detail";
import { HomeScreen } from "./screens/home";
import { LibraryScreen } from "./screens/library";
import { PlayerScreen } from "./screens/player";
import { SearchScreen } from "./screens/search";

export type Screen = ComponentType<{ params: Params }>;

export interface Tab {
  key: string;
  title: string;
  /** The library kind the tab lists; it shows only when the household has one. */
  library?: string;
  screen: Screen;
}

/** The top bar, in order, as on Apple TV. */
export const TABS: Tab[] = [
  { key: "home", title: "Home", screen: HomeScreen },
  { key: "tv", title: "TV", library: "tv", screen: LibraryScreen },
  { key: "movies", title: "Movies", library: "movies", screen: LibraryScreen },
  { key: "search", title: "Search", screen: SearchScreen },
];

/** Screens pushed over the shell by name; params carry ids as canonical strings. */
export const ROUTES: Record<string, Screen> = {
  detail: DetailScreen,
  season: SeasonScreen,
  player: PlayerScreen,
};
