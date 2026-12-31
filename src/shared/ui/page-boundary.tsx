// Every page draws inside one: an error drawing it is reported and its message
// shows in place of the page, while the shell around it stays usable. A
// failure because the device was signed out signs out, and one because it was
// locked opens Who's watching.
import { ApiError } from "@rabbit-ears/core";
import { Component, useEffect, type ReactNode } from "react";
import { unauthorized } from "../app/mismatch";
import { useModel } from "./model-context";

class Boundary extends Component<
  { children: ReactNode; fallback: (error: unknown) => ReactNode },
  { failed: boolean; error?: unknown }
> {
  state = { failed: false, error: undefined as unknown };
  static getDerivedStateFromError(error: unknown) {
    return { failed: true, error };
  }
  render() {
    return this.state.failed ? this.props.fallback(this.state.error) : this.props.children;
  }
}

function PageError({ name, error, onFail }: { name: string; error: unknown; onFail?: () => void }) {
  const model = useModel();
  const signedOut = unauthorized(error);
  const locked = error instanceof ApiError && error.code === "device_locked";
  useEffect(() => {
    if (signedOut) model.signOut();
    else if (locked) void model.switchProfile();
    else {
      model.fail(`${name}.render`, error);
      onFail?.();
    }
  }, [error]); // eslint-disable-line react-hooks/exhaustive-deps
  if (signedOut || locked) return null;
  return (
    <div className="page">
      <div className="error" role="alert">
        {error instanceof Error ? error.message : String(error)}
      </div>
    </div>
  );
}

/** Key it by the page, so another page draws anew. */
export function PageBoundary(p: {
  name: string;
  /** Runs once the error shows in place of the page. */
  onFail?: () => void;
  children: ReactNode;
}) {
  return (
    <Boundary fallback={(e) => <PageError name={p.name} error={e} onFail={p.onFail} />}>
      {p.children}
    </Boundary>
  );
}
