// Server images. The server answers an image only to a device's token, which
// an <img> cannot send. In the shell an <img> reads the server's own address
// and the shell adds the token (shareSignIn in ../platform/host), so the
// WebView caches and decodes it; in a plain browser each image is read through
// the device's fetch, once, as an object URL.
import { artAtWidth } from "@rabbit-ears/core/artwork";
import { useEffect, useRef, useState, type ReactNode } from "react";
import type { AppModel } from "../app/model";
import { webView } from "../platform/host";
import { useModel } from "./model-context";

/** How many images stay in memory; the oldest is let go past it. */
const KEEP = 300;
const cache = new Map<string, Promise<string>>();

/** The object URL of the image at an address the server gave; it rejects when the server does not answer one. */
export function serverImage(
  url: string,
  fetch: (req: Request) => Promise<Response>,
  token?: string,
): Promise<string> {
  const kept = cache.get(url);
  if (kept) {
    cache.delete(url);
    cache.set(url, kept);
    return kept;
  }
  const loading = fetch(
    new Request(url, { headers: token ? { Authorization: `Bearer ${token}` } : {} }),
  ).then(async (res) => {
    if (!res.ok) throw new Error(`${res.status} for ${url}`);
    return URL.createObjectURL(await res.blob());
  });
  loading.catch(() => cache.delete(url));
  cache.set(url, loading);
  while (cache.size > KEEP) {
    const [oldest, pending] = cache.entries().next().value!;
    cache.delete(oldest);
    pending.then((u) => URL.revokeObjectURL(u)).catch(() => {});
  }
  return loading;
}

/** The src of a server image path for an <img>; undefined without one, and in a browser until read. */
function useImage(model: AppModel, path: string | null | undefined): string | undefined {
  const url = model.url(path);
  const shell = webView() !== undefined;
  const [src, setSrc] = useState<{ url: string; src: string }>();
  useEffect(() => {
    if (!url || shell) return;
    let live = true;
    serverImage(url, model.fetch, model.bearer)
      .then((s) => live && setSrc({ url, src: s }))
      .catch(() => {});
    return () => {
      live = false;
    };
  }, [url, model, shell]);
  if (shell) return url;
  return src && src.url === url ? src.src : undefined;
}

/** A server image filling its box, loaded as the box nears the screen. */
export function Art({ path }: { path?: string }) {
  const box = useRef<HTMLDivElement>(null);
  // The shell's WebView defers each image itself. A browser without IntersectionObserver, as the
  // unit tests' DOM, reads every image at once.
  const [near, setNear] = useState(
    () => webView() !== undefined || typeof IntersectionObserver === "undefined",
  );
  useEffect(() => {
    const node = box.current;
    if (!node || near) return;
    const watch = new IntersectionObserver(
      (seen) => seen.some((s) => s.isIntersecting) && setNear(true),
      { rootMargin: "600px" },
    );
    watch.observe(node);
    return () => watch.disconnect();
  }, [near]);
  // The box's widest size in device pixels, so a server with narrower copies sends the least that
  // fills it; 0 when it can't be measured, which asks for the image itself. Undefined until read.
  const [width, setWidth] = useState<number | undefined>(() =>
    typeof ResizeObserver === "undefined" ? 0 : undefined,
  );
  useEffect(() => {
    const node = box.current;
    if (!node || typeof ResizeObserver === "undefined") return;
    const watch = new ResizeObserver(([size]) => {
      const px = Math.ceil(size.contentRect.width * (globalThis.devicePixelRatio || 1));
      setWidth((w) => Math.max(w ?? 0, px));
    });
    watch.observe(node);
    return () => watch.disconnect();
  }, []);
  const model = useModel();
  const sized = width ? artAtWidth(path, width, model.health) : path;
  const src = useImage(model, near && width !== undefined ? sized : undefined);
  return (
    <div ref={box} className="art">
      {src && <img src={src} alt="" loading="lazy" draggable={false} />}
    </div>
  );
}

/** A server image, with fallback in its place until the image has loaded, and for good if it fails. */
export function ImageOr({ path, fallback }: { path?: string | null; fallback: ReactNode }) {
  const src = useImage(useModel(), path);
  const [loaded, setLoaded] = useState<string>();
  const shown = src !== undefined && loaded === src;
  return (
    <>
      {!shown && fallback}
      {src && (
        <img
          src={src}
          alt=""
          style={shown ? undefined : { display: "none" }}
          onLoad={() => setLoaded(src)}
        />
      )}
    </>
  );
}
