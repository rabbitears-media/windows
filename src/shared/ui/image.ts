// Server images as object URLs. The server answers an image only to a device's
// token, which an <img> cannot send, and on an Xbox only the shell reaches the
// server's API; so each image is read through the device's fetch, once.
import { useEffect, useState } from "react";
import type { AppModel } from "../app/model";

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

/** The src of a server image path for an <img>, once read; undefined until then or without one. */
export function useImage(model: AppModel, path: string | null | undefined): string | undefined {
  const url = model.url(path);
  const [src, setSrc] = useState<{ url: string; src: string }>();
  useEffect(() => {
    if (!url) return;
    let live = true;
    serverImage(url, model.fetch, model.bearer)
      .then((s) => live && setSrc({ url, src: s }))
      .catch(() => {});
    return () => {
      live = false;
    };
  }, [url, model]);
  return src && src.url === url ? src.src : undefined;
}
