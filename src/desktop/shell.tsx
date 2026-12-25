// The window once a profile is chosen, as on the Mac: a sidebar of sections
// with the profile at its foot, a toolbar with the page's title and Search, and
// the page. Pages pushed over a section go back with the toolbar's Back, the
// mouse's back button or Alt+Left.
import { ok } from "@rabbit-ears/core";
import { Film, House, Search, Tv, ChevronLeft } from "lucide-static";
import { useEffect, useMemo, useState } from "react";
import { useModel } from "../shared/ui/model-context";
import { NavContext, type Nav } from "./nav";
import { ROUTES, SECTIONS, type Params } from "./routes";
import { Avatar } from "./screens/who";

const ICONS: Record<string, string> = { house: House, tv: Tv, film: Film };

export function Svg({ svg, size = 18 }: { svg: string; size?: number }) {
  const sized = svg
    .replace(/width="24"/, `width="${size}"`)
    .replace(/height="24"/, `height="${size}"`);
  return <span className="svg" aria-hidden dangerouslySetInnerHTML={{ __html: sized }} />;
}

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
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.altKey && e.key === "ArrowLeft") nav.back();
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
  const top = stack[stack.length - 1];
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
  return (
    <NavContext.Provider value={nav}>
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
              <button className="icon-button" aria-label="Back" onClick={nav.back}>
                <Svg svg={ChevronLeft} />
              </button>
            )}
            <h1 className="page-title">{top ? "" : shown.title}</h1>
            <label className="search">
              <Svg svg={Search} size={16} />
              <input
                aria-label="Search"
                placeholder="Search"
                value={query}
                onChange={(e) => search(e.target.value)}
              />
            </label>
          </header>
          <div className="content" key={top ? stack.length : shown.key}>
            <Page params={params} />
          </div>
        </main>
      </div>
    </NavContext.Provider>
  );
}
