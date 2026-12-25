// The window once a profile is chosen, as on the Mac: a sidebar of sections
// with the profile at its foot, a toolbar with Back, the page's title and
// Search, and the page. Pages pushed over a section go back with the
// toolbar's Back, the mouse's back button, Alt+Left or Backspace outside a
// text field; Ctrl+F goes to Search. The player fills the window.
import { ok } from "@rabbit-ears/core";
import { ChevronLeft, Film, House, Search, Tv } from "lucide-static";
import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from "react";
import { useModel } from "../shared/ui/model-context";
import { NavContext, TitleContext, type Nav } from "./nav";
import { FULL_WINDOW, ROUTES, SECTIONS, type Params } from "./routes";
import { Avatar } from "./screens/who";
import { isEditing, shellAction } from "./shell-keys";
import { Shortcuts } from "./shortcuts";
import { Svg } from "./ui";
import "./browse.css";

const ICONS: Record<string, string> = { house: House, tv: Tv, film: Film };

interface Pushed {
  route: string;
  params: Params;
}

export function Shell() {
  const model = useModel();
  const [section, setSection] = useState("home");
  const [stack, setStack] = useState<Pushed[]>([]);
  const [kinds, setKinds] = useState<Set<string>>();
  const [query, setQuery] = useState("");
  const [title, setTitle] = useState<{ depth: number; text: string }>();
  const [revision, setRevision] = useState(0);
  const [help, setHelp] = useState(false);
  const field = useRef<HTMLInputElement>(null);
  useEffect(() => {
    let live = true;
    ok(model.api.GET("/libraries"))
      .then((libs) => live && setKinds(new Set(libs.items.map((l) => l.kind))))
      .catch((e) => model.fail("shell.libraries", e));
    return () => {
      live = false;
    };
  }, [model]);
  const sections = SECTIONS.filter((s) => !s.library || kinds?.has(s.library));
  const shown = sections.find((s) => s.key === section) ?? sections[0];
  const nav: Nav = useMemo(
    () => ({
      push: (route, params = {}) => setStack((s) => [...s, { route, params }]),
      back: () => setStack((s) => s.slice(0, -1)),
      section: (key) => {
        setStack([]);
        setSection(key);
      },
    }),
    [],
  );
  const top = stack[stack.length - 1];
  const full = !!top && FULL_WINDOW.has(top.route);
  const offered = sections.map((s) => s.key).join(" ");
  // The keys are listened for once and read these as of the last commit, so a key pressed as soon
  // as a change is drawn, before its passive effects run, sees it.
  const latest = useRef({ full, help, offered });
  useLayoutEffect(() => {
    latest.current = { full, help, offered };
  });
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.defaultPrevented) return;
      const { full, help, offered } = latest.current;
      if (help) {
        if (e.key === "Escape") setHelp(false);
        return;
      }
      const action = shellAction(e, isEditing(document.activeElement));
      // Over the player only Back applies.
      if (!action || (full && action !== "back")) return;
      e.preventDefault();
      switch (action) {
        case "back":
          return nav.back();
        case "search":
          field.current?.focus();
          return field.current?.select();
        case "refresh":
          return setRevision((r) => r + 1);
        case "shortcuts":
          return setHelp(true);
        default:
          if (offered.split(" ").includes(action)) nav.section(action);
      }
    };
    const onMouse = (e: MouseEvent) => {
      if (e.button === 3) nav.back();
    };
    window.addEventListener("keydown", onKey);
    window.addEventListener("mouseup", onMouse);
    return () => {
      window.removeEventListener("keydown", onKey);
      window.removeEventListener("mouseup", onMouse);
    };
  }, [nav]);
  // A pushed page names itself once it knows its title; a page under it no longer does.
  const depth = stack.length;
  const nameTitle = useCallback((text: string) => setTitle({ depth, text }), [depth]);
  const Page = top ? ROUTES[top.route] : shown.page;
  const params = top ? top.params : { library: shown.library ?? "" };
  const search = (q: string) => {
    setQuery(q);
    if (!q.trim()) return;
    setStack((s) =>
      s.at(-1)?.route === "search"
        ? [...s.slice(0, -1), { route: "search", params: { q } }]
        : [...s, { route: "search", params: { q } }],
    );
  };
  if (full)
    return (
      <NavContext.Provider value={nav}>
        <Page key={stack.length} params={params} />
      </NavContext.Provider>
    );
  return (
    <NavContext.Provider value={nav}>
      <TitleContext.Provider value={nameTitle}>
        <div className="window">
          <nav className="sidebar" aria-label="Sections">
            {sections.map((s) => (
              <button
                key={s.key}
                className={"section" + (!top && s.key === shown.key ? " current" : "")}
                aria-current={!top && s.key === shown.key ? "page" : undefined}
                onClick={() => nav.section(s.key)}
              >
                <Svg svg={ICONS[s.icon]} />
                {s.title}
              </button>
            ))}
            <div className="sidebar-foot">
              {model.profile && (
                <button
                  className="section"
                  onClick={() => model.switchProfile()}
                  title="Switch profile"
                >
                  <Avatar profile={model.profile} size={24} />
                  {model.profile.name}
                </button>
              )}
            </div>
          </nav>
          <main className="main">
            <header className="toolbar">
              {top && (
                <button className="back" aria-label={`Back to ${shown.title}`} onClick={nav.back}>
                  <Svg svg={ChevronLeft} size={16} />
                  {shown.title}
                </button>
              )}
              <h1 className="page-title">
                {top ? (title?.depth === depth ? title.text : "") : shown.title}
              </h1>
              <label className="search">
                <Svg svg={Search} size={16} />
                <input
                  ref={field}
                  aria-label="Search"
                  placeholder="Search"
                  value={query}
                  onChange={(e) => search(e.target.value)}
                />
              </label>
            </header>
            <div className="content" key={`${top ? stack.length : shown.key} ${revision}`}>
              <Page params={params} />
            </div>
          </main>
        </div>
        {help ? <Shortcuts close={() => setHelp(false)} /> : null}
      </TitleContext.Provider>
    </NavContext.Provider>
  );
}
