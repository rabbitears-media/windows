import { useCallback, useEffect, useRef, useState } from "react";
import { useModel } from "./model-context";

/** What load reads, read again by reload; failed once a read fails, reported under context. */
export function useLoad<T>(context: string, load: () => Promise<T>) {
  const model = useModel();
  const [value, setValue] = useState<T>();
  const [failed, setFailed] = useState(false);
  const run = useRef(load);
  const latest = useRef(0);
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
  return { value, failed, reload, set: setValue };
}
