// Browsing: the top bar of tabs over the tab's screen, and screens pushed over
// both, each kept, hidden, under the one over it. Focus resting on a tab, or
// Down from it, shows it. A library tab once shown is kept, hidden, while
// another shows, so its titles are not read again.
// Back closes the top pushed screen, then returns to Home, then is the
// system's; Y opens Search.
import {
  doesFocusableExist,
  getCurrentFocusKey,
  setFocus,
  SpatialNavigation,
} from "@noriginmedia/norigin-spatial-navigation";
import { ok } from "@rabbit-ears/core";
import {
  useCallback,
  useEffect,
  useMemo,
  useRef,
  useState,
  useSyncExternalStore,
  type ReactNode,
} from "react";
import { flushSync } from "react-dom";
import { useLive } from "../shared/ui/live";
import { PageBoundary } from "../shared/ui/page-boundary";
import { ShownContext, useChanges, useShown } from "../shared/ui/shown";
import { Button, FocusGroup, forgetFocus, useFocusRef } from "./focus";
import { Icon } from "./icon";
import { useModel } from "../shared/ui/model-context";
import { NavProvider, updateRoot, useCommand, type Nav, type Params } from "./nav";
import { ROUTES, TABS, type Tab } from "./routes";
import { SEARCH_FIELD } from "./screens/search";
import { Face } from "./screens/who";

interface Pushed {
  route: string;
  params: Params;
  key: number;
}

let pushes = 0;
const TAB_AREA = "shell-tabs";
const TAB_CONTENT = "shell-tab-content";
const PUSHED = "shell-pushed";
const NOTICE = "shell-notice";
/** A key no control has: focused, the D-pad moves nothing. */
const NOWHERE = "shell-nowhere";
/** How long focus rests on a tab before it shows, so the tabs passed over load nothing. */
const SETTLE_MS = 300;

export function Shell() {
  const model = useModel();
  const [tab, setTab] = useState("home");
  const [visited, setVisited] = useState<string[]>([]);
  const [stack, setStack] = useState<Pushed[]>([]);
  const [kinds, setKinds] = useState<Set<string>>();
  // A change to anything reads the libraries again, so a library added or removed on the server shows.
  const [librariesRead, setLibrariesRead] = useState(0);
  useChanges((changes) => !changes.length && setLibrariesRead((n) => n + 1));
  useLive();
  const notice = useSyncExternalStore(
    (l) => model.subscribe(l),
    () => model.notice,
  );
  useEffect(() => {
    let live = true;
    ok(model.api.GET("/libraries"))
      .then((libs) => {
        if (!live) return;
        const read = new Set<string>(libs.items.map((l) => l.kind));
        setKinds(read);
        // A vanished library's tab goes with it and does not return with the library.
        const gone = (key: string) => {
          const library = TABS.find((t) => t.key === key)?.library;
          return !!library && !read.has(library);
        };
        setTab((t) => (gone(t) ? "home" : t));
        setVisited((v) => v.filter((k) => !gone(k)));
      })
      .catch((e) => {
        model.fail("shell.libraries", e);
        // Unknown before any read, so every library tab shows, and its screen says it failed, with Try again.
        if (live) setKinds((k) => k ?? new Set(TABS.flatMap((t) => t.library ?? [])));
      });
    return () => {
      live = false;
    };
  }, [model, librariesRead]);
  const tabs = TABS.filter((t) => !t.library || kinds?.has(t.library));
  const shown = tabs.find((t) => t.key === tab) ?? tabs[0];
  // The tab focus rests on, until it shows.
  const resting = useRef<{ key: string; timer: ReturnType<typeof setTimeout> }>(undefined);
  const show = useCallback((key: string) => {
    clearTimeout(resting.current?.timer);
    resting.current = undefined;
    setTab(key);
    setVisited((v) => (v.includes(key) ? v : [...v, key]));
  }, []);
  useEffect(() => () => clearTimeout(resting.current?.timer), []);
  const nav: Nav = useMemo(
    () => ({
      push: (route, params = {}) => {
        // The control that opened the screen hides under it, until the screen focuses its own.
        setFocus(NOWHERE);
        setStack((s) => [...s, { route, params, key: ++pushes }]);
      },
      pop: () => setStack((s) => s.slice(0, -1)),
      tab: (key) => {
        setStack([]);
        show(key);
      },
    }),
    [show],
  );
  useCommand(
    "back",
    () => {
      if (stack.length) return nav.pop();
      nav.tab("home");
      setFocus("tab-home");
    },
    () => stack.length > 0 || (resting.current?.key ?? shown.key) !== "home",
  );
  useCommand("search", () => {
    nav.tab("search");
    setFocus("tab-search");
  });
  const top = stack[stack.length - 1];
  return (
    <NavProvider nav={nav}>
      <Layer focusKey={TAB_AREA} refocus={TAB_CONTENT} shown={!top}>
        <TabBar
          tabs={tabs}
          current={shown.key}
          onTab={show}
          onPress={(key) => {
            // Drawn before focus moves into it.
            flushSync(() => show(key));
            if (key === "search") return void setFocus(SEARCH_FIELD);
            forgetFocus(screenKey(key));
            for (const page of document.querySelectorAll(".tab-content .page"))
              page.scrollTo?.({ top: 0 });
          }}
          onRest={(key) => {
            clearTimeout(resting.current?.timer);
            resting.current = { key, timer: setTimeout(() => show(key), SETTLE_MS) };
            updateRoot();
          }}
          onAway={() => {
            clearTimeout(resting.current?.timer);
            resting.current = undefined;
            updateRoot();
          }}
          onLeave={() => {
            const key = resting.current?.key;
            // Drawn before the D-pad looks below the bar for where to go.
            if (key) flushSync(() => show(key));
          }}
        />
        <FocusGroup className="tab-content" focusKey={TAB_CONTENT}>
          {tabs
            .filter((t) => t === shown || (t.library && visited.includes(t.key)))
            .map((t) => (
              <Kept key={t.key} focusKey={screenKey(t.key)} shown={t === shown}>
                <PageBoundary name={t.key} onFail={() => refocusTab(t.key)}>
                  <t.screen params={{ library: t.library ?? "" }} />
                </PageBoundary>
              </Kept>
            ))}
        </FocusGroup>
      </Layer>
      {stack.map((p) => {
        const Pushed = ROUTES[p.route];
        return (
          <Layer key={p.key} focusKey={pushed(p)} shown={p === top} boundary>
            <PageBoundary name={p.route}>
              <Pushed params={p.params} />
            </PageBoundary>
          </Layer>
        );
      })}
      {notice && (
        <Notice
          text={notice}
          shown={top ? pushed(top) : TAB_AREA}
          onDone={() => model.tell(undefined)}
        />
      )}
    </NavProvider>
  );
}

const screenKey = (tab: string) => `screen-${tab}`;
const pushed = (p: Pushed) => `${PUSHED}-${p.key}`;

/** Focus in a tab's screen that failed goes to its tab, in reach of the others. */
function refocusTab(key: string) {
  const at = getCurrentFocusKey();
  // The screen's controls may be gone, or only queued for removal.
  if (
    !doesFocusableExist(at) ||
    at === TAB_CONTENT ||
    SpatialNavigation.isDescendantOf(at, TAB_CONTENT)
  )
    setFocus(`tab-${key}`);
}

/**
 * A screen of the stack, hidden under a screen pushed over it. Shown again
 * with the control that had focus gone, it gives focus back to the one it last
 * had in refocus, else in itself.
 */
function Layer(p: {
  focusKey: string;
  refocus?: string;
  shown: boolean;
  boundary?: boolean;
  children: ReactNode;
}) {
  const covered = useRef(false);
  const { shown, focusKey, refocus } = p;
  useEffect(() => {
    if (!shown) covered.current = true;
    else if (covered.current) {
      covered.current = false;
      const at = getCurrentFocusKey();
      // The covering screen's controls may be gone, or only queued for removal.
      if (
        !SpatialNavigation.isDescendantOf(at, focusKey) &&
        !SpatialNavigation.isDescendantOf(at, NOTICE)
      )
        setFocus(refocus ?? focusKey);
    }
  }, [shown, focusKey, refocus]);
  return (
    <Kept focusKey={focusKey} shown={shown} boundary={p.boundary}>
      {p.children}
    </Kept>
  );
}

/** A screen kept while hidden, doing nothing, and out of the D-pad's reach, which would find hidden controls too. */
function Kept(p: { focusKey?: string; shown: boolean; boundary?: boolean; children: ReactNode }) {
  return (
    <ShownContext.Provider value={useShown() && p.shown}>
      <FocusGroup
        focusKey={p.focusKey}
        focusable={p.shown}
        boundary={p.boundary}
        style={p.shown ? undefined : { display: "none" }}
      >
        {p.children}
      </FocusGroup>
    </ShownContext.Provider>
  );
}

/** Shows a tab clicked at once, one focused once focus rests on it, or on Down, which leaves the bar. */
function TabBar(p: {
  tabs: Tab[];
  current: string;
  onTab(key: string): void;
  /** A on a tab: Search goes on to its field, another tab starts over at its top. */
  onPress(key: string): void;
  onRest(key: string): void;
  /** Focus moved from a tab to the profile button: the tab passed over does not show. */
  onAway(): void;
  onLeave(): void;
}) {
  const model = useModel();
  return (
    <FocusGroup className="top-bar" focusKey="top-bar">
      <div className="tabs">
        {p.tabs.map((t) => (
          <TabButton
            key={t.key}
            tab={t}
            current={t.key === p.current}
            onFocus={() => p.onRest(t.key)}
            onClick={() => p.onTab(t.key)}
            onPress={() => p.onPress(t.key)}
            onDown={p.onLeave}
          />
        ))}
      </div>
      {model.profile && <ProfileButton onFocus={p.onAway} />}
    </FocusGroup>
  );
}

function TabButton(p: {
  tab: Tab;
  current: boolean;
  onFocus(): void;
  onClick(): void;
  onPress(): void;
  onDown(): void;
}) {
  const { ref: fref, focused } = useFocusRef({
    onFocus: p.onFocus,
    onPress: p.onPress,
    onArrowPress: (direction) => {
      if (direction === "down") p.onDown();
      return true;
    },
    focusKey: `tab-${p.tab.key}`,
  });
  return (
    <div
      ref={fref}
      tabIndex={-1}
      role="tab"
      aria-selected={p.current}
      className={"tab" + (p.current ? " current" : "") + (focused ? " focused" : "")}
      onClick={p.onClick}
    >
      {p.tab.key === "search" && <Icon name="search" size={30} />}
      {p.tab.title}
    </div>
  );
}

function ProfileButton(p: { onFocus(): void }) {
  const model = useModel();
  const press = () => void model.switchProfile();
  const { ref: fref, focused } = useFocusRef({
    onFocus: p.onFocus,
    onPress: press,
    focusKey: "profile",
  });
  return (
    <div
      ref={fref}
      tabIndex={-1}
      role="button"
      aria-label={`Profile: ${model.profile!.name}`}
      className={"profile-button" + (focused ? " focused" : "")}
      onClick={press}
    >
      <Face profile={model.profile!} size={80} />
    </div>
  );
}

/** A line to read until OK, which gives focus back where it was, or to the screen shown when that control is gone. */
function Notice({ text, shown, onDone }: { text: string; shown: string; onDone(): void }) {
  const [before] = useState(() => getCurrentFocusKey());
  // Focus moves before the notice goes, so its OK is not focused as it unmounts.
  const done = () => setFocus(before && doesFocusableExist(before) ? before : shown).then(onDone);
  useCommand("back", () => void done());
  return (
    <div className="notice" role="alert">
      <span>{text}</span>
      <FocusGroup focusKey={NOTICE} autoFocus boundary>
        <Button title="OK" onPress={done} />
      </FocusGroup>
    </div>
  );
}
