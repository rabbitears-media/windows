// The window once a profile is chosen, as on the Mac: a sidebar of sections
// with the profile at its foot, a toolbar with Back, the page's title and
// Search, and the page. A library section visited stays, hidden, while another
// is chosen. Pages pushed over a section, each kept, hidden, under the one over
// it, stay the section's while another is chosen, and go back with the
// toolbar's Back, the mouse's back button, Alt+Left or Backspace outside a text
// field, and forward again with the mouse's forward button or Alt+Right; Ctrl+F
// goes to Search. The player fills the window.
import { ok } from "@rabbit-ears/core";
import { ChevronLeft, Film, House, Search, Tv } from "lucide-static";
import {
  useCallback,
  useEffect,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { useLive } from "../shared/ui/live";
import { useModel } from "../shared/ui/model-context";
import { PageBoundary } from "../shared/ui/page-boundary";
import { ShownContext, useChanges } from "../shared/ui/shown";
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
  key: number;
  title?: string;
}

interface Pages {
  stack: Pushed[];
  /** The pages left by Back, newest last, until another page is opened. */
  ahead: Pushed[];
}

let pushes = 0;

export function Shell() {
  const model = useModel();
  // The section in view and its pages; away holds those of the sections left.
  const [{ section, stack }, setPages] = useState<
    Pages & { section: string; away: Record<string, Pages> }
  >({ section: "home", stack: [], ahead: [], away: {} });
  const setStack = useCallback(
    (f: (s: Pushed[]) => Pushed[]) => setPages((p) => ({ ...p, stack: f(p.stack) })),
    [],
  );
  const [kinds, setKinds] = useState<Set<string>>();
  // Ctrl+R, or a change to anything, reads the libraries again, so a library added or removed on the server shows.
  const [librariesRead, setLibrariesRead] = useState(0);
  useChanges((changes) => !changes.length && setLibrariesRead((n) => n + 1));
  useLive();
  // Per section, so Ctrl+R draws only the one shown anew.
  const [revisions, setRevisions] = useState<Record<string, number>>({});
  const [visited, setVisited] = useState<string[]>([]);
  const [help, setHelp] = useState(false);
  // Set as Ctrl+R draws a page anew with focus in it, for the page that replaces it to take.
  const lost = useRef(false);
  const takeLost = useCallback(() => {
    const was = lost.current;
    lost.current = false;
    return was;
  }, []);
  const field = useRef<HTMLInputElement>(null);
  useEffect(() => {
    let live = true;
    ok(model.api.GET("/libraries"))
      .then((libs) => {
        if (!live) return;
        const kinds = new Set<string>(libs.items.map((l) => l.kind));
        setKinds(kinds);
        // A vanished section's pages go with it, as on the Mac, and do not return with the library.
        setPages((p) => {
          const left = SECTIONS.find((s) => s.key === p.section);
          if (!left?.library || kinds.has(left.library)) return p;
          const away = { ...p.away };
          delete away[p.section];
          return { section: "home", ...(away.home ?? { stack: [], ahead: [] }), away };
        });
      })
      .catch((e) => {
        model.fail("shell.libraries", e);
        // Unknown before any read, so every library tab shows, and its screen says it failed, with Try again.
        if (live) setKinds((k) => k ?? new Set(SECTIONS.flatMap((s) => s.library ?? [])));
      });
    return () => {
      live = false;
    };
  }, [model, librariesRead]);
  const sections = SECTIONS.filter((s) => !s.library || kinds?.has(s.library));
  const shown = sections.find((s) => s.key === section) ?? sections[0];
  // Home holds one read and goes unkept, so each visit shows what changed elsewhere.
  const mounted = sections.filter((s) => s === shown || visited.includes(s.key));
  const nav: Nav = useMemo(
    () => ({
      push: (route, params = {}) => {
        const key = ++pushes;
        setPages((p) => ({ ...p, stack: [...p.stack, { route, params, key }], ahead: [] }));
      },
      back: () =>
        setPages((p) => {
          const left = p.stack.at(-1);
          if (!left) return p;
          // Going forward onto the player would start playing again.
          const ahead = FULL_WINDOW.has(left.route) ? [] : [...p.ahead, left];
          return { ...p, stack: p.stack.slice(0, -1), ahead };
        }),
      section: (key) => {
        setPages((p) =>
          key === p.section
            ? { ...p, stack: [], ahead: [] }
            : {
                section: key,
                ...(p.away[key] ?? { stack: [], ahead: [] }),
                away: {
                  ...p.away,
                  // Coming back to the section must not start playing again.
                  [p.section]: {
                    stack: p.stack.filter((s) => !FULL_WINDOW.has(s.route)),
                    ahead: p.ahead,
                  },
                },
              },
        );
        if (SECTIONS.some((s) => s.key === key && s.library)) {
          setVisited((v) => (v.includes(key) ? v : [...v, key]));
        }
      },
    }),
    [],
  );
  const forward = useCallback(
    () =>
      setPages((p) => {
        const next = p.ahead.at(-1);
        if (!next) return p;
        return {
          ...p,
          stack: [...p.stack, { ...next, key: ++pushes }],
          ahead: p.ahead.slice(0, -1),
        };
      }),
    [],
  );
  const top = stack[stack.length - 1];
  const under = (stack.length > 1 ? stack[stack.length - 2].title : undefined) ?? shown.title;
  const full = !!top && FULL_WINDOW.has(top.route);
  const offered = sections.map((s) => s.key).join(" ");
  // The keys are listened for once and read these as of the last commit, so a key pressed as soon
  // as a change is drawn, before its passive effects run, sees it.
  const depth = stack.length;
  const latest = useRef({ full, help, offered, depth, shown: shown.key });
  useLayoutEffect(() => {
    latest.current = { full, help, offered, depth, shown: shown.key };
  });
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.defaultPrevented) return;
      const { full, help, offered, depth, shown } = latest.current;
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
        case "forward":
          return forward();
        case "search":
          field.current?.focus();
          return field.current?.select();
        case "refresh": {
          setLibrariesRead((n) => n + 1);
          lost.current = !!document.activeElement?.closest(".main > .content");
          // The page shown is drawn anew; those under it are kept.
          if (!depth) return setRevisions((r) => ({ ...r, [shown]: (r[shown] ?? 0) + 1 }));
          const key = ++pushes;
          return setStack((s) => [...s.slice(0, -1), { ...s[s.length - 1], key }]);
        }
        case "shortcuts":
          return setHelp(true);
        default:
          if (offered.split(" ").includes(action)) nav.section(action);
      }
    };
    const onMouse = (e: MouseEvent) => {
      if (e.button === 3) nav.back();
      if (e.button === 4) forward();
    };
    window.addEventListener("keydown", onKey);
    window.addEventListener("mouseup", onMouse);
    return () => {
      window.removeEventListener("keydown", onKey);
      window.removeEventListener("mouseup", onMouse);
    };
  }, [nav, forward, setStack]);
  const nameTitle = useCallback(
    (key: number, title: string) =>
      setStack((s) => s.map((p) => (p.key === key ? { ...p, title } : p))),
    [setStack],
  );
  // The field shows the text of the search page in the stack: no page, no text.
  const query = stack.findLast((p) => p.route === "search")?.params.q ?? "";
  const search = (q: string) => {
    const key = ++pushes;
    setPages((p) => {
      if (!q.trim()) {
        const kept = p.stack.filter((s) => s.route !== "search");
        return kept.length === p.stack.length ? p : { ...p, stack: kept, ahead: [] };
      }
      const last = p.stack.at(-1);
      return {
        ...p,
        stack:
          last?.route === "search"
            ? [...p.stack.slice(0, -1), { ...last, params: { q } }]
            : [...p.stack, { route: "search", params: { q }, key }],
        ahead: [],
      };
    });
  };
  // A full-window page hides the toolbar, so its error would leave no way back.
  const leaveFailed = () => {
    nav.back();
    model.tell("Couldn’t play it.");
  };
  const page = (p: Pushed) => {
    const Page = ROUTES[p.route];
    const fullWindow = FULL_WINDOW.has(p.route);
    return (
      <Kept
        key={p.key}
        shown={p === top}
        at={p.key}
        name={nameTitle}
        takeLost={takeLost}
        className={fullWindow ? undefined : "content"}
      >
        <PageBoundary name={p.route} onFail={fullWindow ? leaveFailed : undefined}>
          <Page params={p.params} />
        </PageBoundary>
      </Kept>
    );
  };
  return (
    <NavContext.Provider value={nav}>
      <>
        <div className="window" style={full ? { display: "none" } : undefined}>
          <nav className="sidebar" aria-label="Sections">
            {sections.map((s) => (
              <button
                key={s.key}
                className={"section" + (s.key === shown.key ? " current" : "")}
                aria-current={s.key === shown.key ? "page" : undefined}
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
                <button className="back" aria-label={`Back to ${under}`} onClick={nav.back}>
                  <Svg svg={ChevronLeft} size={16} />
                  {under}
                </button>
              )}
              <h1 className="page-title">{top ? (top.title ?? "") : shown.title}</h1>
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
            {mounted.map((s) => (
              <Kept
                key={`${s.key} ${revisions[s.key] ?? 0}`}
                shown={!top && s === shown}
                at={0}
                name={nameTitle}
                takeLost={takeLost}
                className="content"
              >
                <PageBoundary name={s.key}>
                  <s.page params={{ library: s.library ?? "" }} />
                </PageBoundary>
              </Kept>
            ))}
            {stack.map((p) => !FULL_WINDOW.has(p.route) && page(p))}
          </main>
        </div>
        {stack.map((p) => FULL_WINDOW.has(p.route) && page(p))}
        {help ? <Shortcuts close={() => setHelp(false)} /> : null}
      </>
    </NavContext.Provider>
  );
}

/**
 * Puts a page's scroll back as it shows. A layout effect of the page itself would run after those
 * of the children, which measure the page's scroll by then (useRows), so this is drawn ahead of them.
 */
function Scrolled({ shown, restore }: { shown: boolean; restore: () => void }) {
  useLayoutEffect(() => {
    if (shown) restore();
  }, [shown, restore]);
  return null;
}

/**
 * A page of the stack, hidden under a page pushed over it; shown again, it is scrolled where it was,
 * and, if focus was lost with the page that covered it, the control that last had focus in it has it
 * again. A page drawn anew has no such control, so it takes focus itself when `takeLost` says it was
 * focused before.
 */
function Kept(p: {
  shown: boolean;
  at: number;
  name: (at: number, title: string) => void;
  takeLost: () => boolean;
  className?: string;
  children: ReactNode;
}) {
  const { shown, at, name, takeLost } = p;
  const named = useCallback((title: string) => name(at, title), [name, at]);
  const box = useRef<HTMLDivElement>(null);
  const scrolled = useRef(0);
  const focused = useRef<EventTarget | null>(null);
  const restore = useCallback(() => {
    if (box.current) box.current.scrollTop = scrolled.current;
  }, []);
  useLayoutEffect(() => {
    const page = box.current;
    const was = focused.current;
    const drawnAnew = shown && takeLost();
    const holder = document.activeElement;
    if (!shown || !page || (holder && holder !== document.body)) return;
    if (was instanceof HTMLElement && was.isConnected && page.contains(was)) was.focus();
    else if (drawnAnew) page.focus();
  }, [shown, takeLost]);
  return (
    <ShownContext.Provider value={shown}>
      <TitleContext.Provider value={named}>
        <div
          ref={box}
          className={p.className}
          style={shown ? undefined : { display: "none" }}
          tabIndex={-1}
          onFocus={(e) => {
            focused.current = e.target;
          }}
          onScroll={(e) => {
            if (shown) scrolled.current = e.currentTarget.scrollTop;
          }}
        >
          <Scrolled shown={shown} restore={restore} />
          {p.children}
        </div>
      </TitleContext.Provider>
    </ShownContext.Provider>
  );
}
