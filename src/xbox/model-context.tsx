import { createContext, useContext, useSyncExternalStore, type ReactNode } from "react";
import type { AppModel } from "../shared/app/model";

const ModelContext = createContext<AppModel | undefined>(undefined);

export function ModelProvider({ model, children }: { model: AppModel; children: ReactNode }) {
  return <ModelContext.Provider value={model}>{children}</ModelContext.Provider>;
}

/** The app model; the calling component renders again on each change it announces. */
export function useModel(): AppModel {
  const model = useContext(ModelContext);
  if (!model) throw new Error("useModel outside ModelProvider");
  useSyncExternalStore(
    (l) => model.subscribe(l),
    () => model.phase,
  );
  useSyncExternalStore(
    (l) => model.subscribe(l),
    () => model.me,
  );
  return model;
}
