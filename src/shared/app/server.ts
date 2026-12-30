// Finding the server a person types: over TLS first, then plain http at the
// server's own port, which the person must accept before it is used.
import { API_BASE, createApi, ok, type Schemas } from "@rabbit-ears/core";
import { patiently } from "./mismatch";

/** The port a server listens on for plain http unless told otherwise. */
export const DEFAULT_PORT = 8477;

export interface Address {
  host: string;
  /** Absent for TLS's own. */
  port?: number;
}

export interface Found {
  /** The server's origin, as `https://media.example.com`. */
  base: string;
  encrypted: boolean;
  health: Schemas["Health"];
}

/** What a person typed, tidied to a host and a port; a scheme, path or query typed with it is dropped. */
export function parseAddress(input: string): Address | undefined {
  const m = /^(?:(https?):\/\/)?(\[[0-9a-f:.]+\]|[a-z0-9.-]+)(?::(\d{1,5}))?(?:[/?#].*)?$/i.exec(
    input.trim(),
  );
  if (!m || /^[.-]|[.-]$/.test(m[2])) return undefined;
  const port = m[3] ? Number(m[3]) : undefined;
  if (port !== undefined && (port < 1 || port > 65535)) return undefined;
  return { host: m[2].toLowerCase(), ...(port !== undefined && port !== 443 && { port }) };
}

/** Where a server at address is asked, in order: TLS, then plain http, at 80 only when typed. */
export function candidates({ host, port }: Address): { base: string; encrypted: boolean }[] {
  return [
    { base: `https://${host}${port ? `:${port}` : ""}`, encrypted: true },
    {
      base: port === 80 ? `http://${host}` : `http://${host}:${port ?? DEFAULT_PORT}`,
      encrypted: false,
    },
  ];
}

export class NoServer extends Error {}

/** The first candidate whose health check answers; NoServer when none does. */
export async function findServer(
  input: string,
  fetch: (req: Request) => Promise<Response> = (r) => globalThis.fetch(r),
): Promise<Found> {
  const address = parseAddress(input);
  if (!address) throw new NoServer("That isn’t a server address.");
  for (const c of candidates(address)) {
    try {
      const api = createApi({ baseUrl: c.base + API_BASE, fetch });
      const health = await patiently(ok(api.GET("/health")));
      if (health.status === "ok") return { ...c, health };
    } catch {
      // The next candidate, or none.
    }
  }
  throw new NoServer(`No Rabbit Ears server answered at ${input.trim()}.`);
}
