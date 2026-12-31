import { useCallback, useEffect, useRef, useState } from "react";
import { useModel } from "./model-context";

/**
 * What load reads, read again by reload; failed once a read fails, reported
 * under context. refresh applies a partial read to what is loaded, after
 * every refresh started before it, unless a reload has started since.
 */
export function useLoad<T>(context: string, load: () => Promise<T>) {
  const model = useModel();
  const [value, setValue] = useState<T>();
  const [failed, setFailed] = useState(false);
  const run = useRef(load);
  const latest = useRef(0);
  const applied = useRef<Promise<unknown>>(Promise.resolve());
  useEffect(() => {
    run.current = load;
  });
  const reload = useCallback(() => {
    let live = true;
    const mine = ++latest.current;
    run
      .current()
      .then((v) => {
        if (!live || latest.current !== mine) return;
        setValue(v);
        setFailed(false);
      })
      .catch((e) => {
        if (!live || latest.current !== mine) return;
        model.fail(context, e);
        setFailed(true);
      });
    return () => {
      live = false;
    };
  }, [model, context]);
  const refresh = useCallback(<R>(read: Promise<R>, apply: (v: T, r: R) => T) => {
    const reloads = latest.current;
    // Each read names only its own titles, so an older one still applies, before a newer one.
    const done = Promise.all([read, applied.current]).then(([r]) => {
      if (latest.current === reloads) setValue((v) => v && apply(v, r));
    });
    applied.current = done.catch(() => {});
    return done;
  }, []);
  return { value, failed, reload, refresh };
}
