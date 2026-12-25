// Browsing: the top bar of tabs over the tab's screen, and screens pushed over
// both. Focusing a tab shows it. Back closes the top pushed screen, then
// returns to Home, then leaves the app; Y opens Search.
import {
  doesFocusableExist,
  getCurrentFocusKey,
  setFocus,
} from "@noriginmedia/norigin-spatial-navigation";
import { ok } from "@rabbit-ears/core";
import { useEffect, useMemo, useState, useSyncExternalStore } from "react";
import { Button, FocusGroup, useFocusRef } from "./focus";
import { Icon } from "./icon";
import { useModel } from "./model-context";
import { NavProvider, useCommand, type Nav, type Params } from "./nav";
import { ROUTES, TABS, type Tab } from "./routes";
import { Face } from "./screens/who";

interface Pushed {
  route: string;
  params: Params;
  key: number;
}

let pushes = 0;
const TAB_AREA = "shell-tabs";
const PUSHED = "shell-pushed";
/** A key no control has: focused, the D-pad moves nothing. */
const NOWHERE = "shell-nowhere";

export function Shell() {
  const model = useModel();
  const [tab, setTab] = useState("home");
  const [stack, setStack] = useState<Pushed[]>([]);
  const [kinds, setKinds] = useState<Set<string>>();
  const notice = useSyncExternalStore(
    (l) => model.subscribe(l),
    () => model.notice,
  );
  useEffect(() => {
    let live = true;
    ok(model.api.GET("/libraries"))
      .then((libs) => live && setKinds(new Set(libs.items.map((l) => l.kind))))
      .catch((e) => model.fail("shell.libraries", e));
    return () => {
      live = false;
    };
  }, [model]);
  const tabs = TABS.filter((t) => !t.library || kinds?.has(t.library));
  const shown = tabs.find((t) => t.key === tab) ?? tabs[0];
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
        setTab(key);
      },
    }),
    [],
  );
  useCommand("back", () => {
    if (stack.length) return nav.pop();
    if (shown.key !== "home") {
      nav.tab("home");
      setFocus("tab-home");
      return;
    }
    return false;
  });
  useCommand("search", () => {
    nav.tab("search");
    setFocus("tab-search");
  });
  const top = stack[stack.length - 1];
  const Pushed = top && ROUTES[top.route];
  return (
    <NavProvider nav={nav}>
      {/* The D-pad would reach hidden controls too: under a pushed screen the tabs are out of its reach. */}
      <FocusGroup
        focusKey={TAB_AREA}
        focusable={!top}
        style={{ display: top ? "none" : undefined }}
      >
        <TabBar tabs={tabs} current={shown.key} onTab={setTab} />
        <div className="tab-content" key={shown.key}>
          <shown.screen params={{ library: shown.library ?? "" }} />
        </div>
      </FocusGroup>
      {Pushed && (
        <FocusGroup className="pushed" key={top.key} focusKey={PUSHED} boundary>
          <Pushed params={top.params} />
        </FocusGroup>
      )}
      {notice && (
        <Notice
          text={notice}
          shown={top ? PUSHED : TAB_AREA}
          onDone={() => model.tell(undefined)}
        />
      )}
    </NavProvider>
  );
}

function TabBar(p: { tabs: Tab[]; current: string; onTab(key: string): void }) {
  const model = useModel();
  return (
    <FocusGroup className="top-bar" focusKey="top-bar">
      <div className="tabs">
        {p.tabs.map((t) => (
          <TabButton
            key={t.key}
            tab={t}
            current={t.key === p.current}
            onFocus={() => p.onTab(t.key)}
          />
        ))}
      </div>
      {model.profile && <ProfileButton />}
    </FocusGroup>
  );
}

function TabButton(p: { tab: Tab; current: boolean; onFocus(): void }) {
  const { ref: fref, focused } = useFocusRef({ onFocus: p.onFocus, focusKey: `tab-${p.tab.key}` });
  return (
    <div
      ref={fref}
      role="tab"
      aria-selected={p.current}
      className={"tab" + (p.current ? " current" : "") + (focused ? " focused" : "")}
      onClick={p.onFocus}
    >
      {p.tab.key === "search" && <Icon name="search" size={30} />}
      {p.tab.title}
    </div>
  );
}

function ProfileButton() {
  const model = useModel();
  const { ref: fref, focused } = useFocusRef({ onPress: () => model.switchProfile() });
  return (
    <div
      ref={fref}
      role="button"
      aria-label="Switch profile"
      className={"profile-button" + (focused ? " focused" : "")}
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
  return (
    <div className="notice" role="alert">
      <span>{text}</span>
      <FocusGroup autoFocus boundary>
        <Button title="OK" onPress={done} />
      </FocusGroup>
    </div>
  );
}
