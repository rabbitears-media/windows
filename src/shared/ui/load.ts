import { useCallback, useEffect, useRef, useState } from "react";
import { useModel } from "./model-context";

/**
 * What load reads, read again by reload; failed once a read fails, reported
 * under context. refresh applies a partial read to what is loaded, unless a
 * reload or a newer refresh has started since.
 */
export function useLoad<T>(context: string, load: () => Promise<T>) {
  const model = useModel();
  const [value, setValue] = useState<T>();
  const [failed, setFailed] = useState(false);
  const run = useRef(load);
  const latest = useRef(0);
  const refreshed = useRef(0);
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
    const mine = ++refreshed.current;
    return read.then((r) => {
      if (latest.current !== reloads || refreshed.current !== mine) return;
      setValue((v) => v && apply(v, r));
    });
  }, []);
  return { value, failed, reload, refresh };
}
