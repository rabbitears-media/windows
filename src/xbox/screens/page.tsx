import type { ReactNode } from "react";
import { Icon } from "../icon";

/** A full screen of onboarding: the server's name over a title, its content, and an error when there is one. */
export function Page(p: { title: string; name?: string; error?: string; children: ReactNode }) {
  return (
    <div className="page">
      <div className="brand">
        <Icon name="tv" size={32} />
        <span>{p.name || "Rabbit Ears"}</span>
      </div>
      <h1>{p.title}</h1>
      {p.children}
      {p.error && <div className="error">{p.error}</div>}
    </div>
  );
}
