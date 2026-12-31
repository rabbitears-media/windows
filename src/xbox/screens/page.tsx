import type { ReactNode } from "react";

/** The Rabbit Ears mark: a TV with its rabbit-ear antenna. */
function Logo({ size = 48 }: { size?: number }) {
  return (
    <svg viewBox="0 0 24 24" width={size} height={size} aria-hidden>
      <path
        d="M12 13 6 3M12 13l6-10"
        fill="none"
        stroke="var(--accent)"
        strokeWidth={2}
        strokeLinecap="round"
        strokeLinejoin="round"
      />
      <rect
        x={4}
        y={13}
        width={16}
        height={8}
        rx={2}
        fill="none"
        stroke="var(--accent)"
        strokeWidth={2}
      />
    </svg>
  );
}

/** The brand mark and the server's name, atop a signed-out screen. */
export function Brand({ name }: { name?: string }) {
  return (
    <div className="brand">
      <Logo />
      <span>{name || "Rabbit Ears"}</span>
    </div>
  );
}

/** An error line, announced as it appears; mounted always, as a screen reader needs, and hidden while there is none. */
export function ErrorLine({ message }: { message?: string }) {
  return (
    <div className="error" role="alert" hidden={!message}>
      {message}
    </div>
  );
}

/** A full screen of onboarding: the server's name over a title, its content, and an error when there is one. */
export function Page(p: { title: string; name?: string; error?: string; children: ReactNode }) {
  return (
    <div className="page">
      <Brand name={p.name} />
      <h1>{p.title}</h1>
      {p.children}
      <ErrorLine message={p.error} />
    </div>
  );
}
