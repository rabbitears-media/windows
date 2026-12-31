// Linking this TV: the server gives a code, the TV shows it with its QR
// image, and polls until an adult approves it elsewhere, which signs it in.
import { API_BASE, ApiError, ok, tooMany, type Api, type Schemas } from "@rabbit-ears/core";
import { MismatchError, checked, usableLink, usablePoll, type Mismatch } from "./mismatch";

export type LinkState =
  | { kind: "starting" }
  | { kind: "waiting"; link: Schemas["DeviceLinkCreated"]; qr: string }
  | { kind: "expired" }
  | { kind: "denied" }
  | { kind: "failed"; message: string }
  | { kind: "approved"; signIn: Schemas["SignInResult"] };

export interface LinkOptions {
  api: Api;
  /** The server's origin. */
  base: string;
  deviceName: string;
  onState(state: LinkState): void;
  /** The mismatch the server names now, asked of an answer this build can't use or a refusal of it. */
  mismatch(refusal?: unknown): Promise<Mismatch | undefined>;
  sleep?: (ms: number) => Promise<void>;
}

/** The server asks for a poll every 5 seconds. */
const INTERVAL = 5000;

/** Runs links until one ends or the function returned is called; a link gone from the server is replaced. */
export function runLink(o: LinkOptions): () => void {
  let stopped = false;
  const sleep = o.sleep ?? ((ms) => new Promise<void>((r) => setTimeout(r, ms)));
  const tell = (s: LinkState) => !stopped && o.onState(s);
  (async () => {
    links: while (!stopped) {
      tell({ kind: "starting" });
      let link: Schemas["DeviceLinkCreated"];
      try {
        link = await checked(
          () =>
            ok(
              o.api.POST("/device-links", {
                body: { deviceName: o.deviceName, platform: PLATFORM },
              }),
            ),
          usableLink,
          o.mismatch,
        );
      } catch (e) {
        const message =
          e instanceof ApiError && e.status === 429
            ? tooMany(e)
            : e instanceof Error
              ? e.message
              : String(e);
        return tell({ kind: "failed", message });
      }
      const qr = `${o.base}${API_BASE}/device-links/${link.id}/qr?token=${encodeURIComponent(
        link.pollToken,
      )}`;
      tell({ kind: "waiting", link, qr });
      while (!stopped) {
        await sleep(INTERVAL);
        if (stopped) return;
        let poll: Schemas["DeviceLinkPoll"];
        try {
          poll = await checked(
            () =>
              ok(
                o.api.GET("/device-links/{linkId}", {
                  params: { path: { linkId: link.id }, query: { token: link.pollToken } },
                }),
              ),
            usablePoll,
            o.mismatch,
          );
        } catch (e) {
          // A server that answered with what this build can't use ends it, saying what to update.
          if (e instanceof MismatchError) return tell({ kind: "failed", message: e.message });
          // The link handed its token to a poll whose answer was lost, or is gone; it never answers again.
          if (e instanceof ApiError && e.status === 404) continue links;
          // An unreachable server or a server error keeps waiting while the code may still be approved.
          if (Date.now() < Date.parse(link.expiresAt) + INTERVAL) continue;
          return tell({ kind: "expired" });
        }
        if (poll.status === "pending") continue;
        if (poll.status === "approved" && poll.signIn)
          return tell({ kind: "approved", signIn: poll.signIn });
        if (poll.status === "denied") return tell({ kind: "denied" });
        if (poll.status === "expired") return tell({ kind: "expired" });
      }
    }
  })();
  return () => {
    stopped = true;
  };
}

/** `media.example.com:8477/link`: where to type the code when the QR cannot be scanned. */
export function linkAddress(base: string, publicUrl?: string): string {
  const url = publicUrl || base;
  return (
    url
      .replace(/^https?:\/\//, "")
      .replace(/\/+$/, "")
      .replace(/:443$|:80$/, "") + "/link"
  );
}

/** A code `XXXX-XXXX` as its two halves; the second is absent for a code without a dash. */
export function codeParts(code: string): [string, string?] {
  const [head, ...rest] = code.split("-");
  return [head, rest.length ? rest.join("-") : undefined];
}

/** Seconds as `M:SS`, or `H:MM:SS` from an hour. */
function clock(seconds: number): string {
  const s = Math.max(0, Math.floor(seconds));
  const [h, m, ss] = [Math.floor(s / 3600), Math.floor(s / 60) % 60, s % 60];
  const pad = (n: number) => String(n).padStart(2, "0");
  return h > 0 ? `${h}:${pad(m)}:${pad(ss)}` : `${m}:${pad(ss)}`;
}

/** What the link screen says of the code; `remaining` seconds are left while it waits. */
export function linkStatus(state: LinkState, remaining?: number): string {
  switch (state.kind) {
    case "starting":
      return "Getting a code.";
    case "waiting":
      return remaining === undefined || remaining <= 0
        ? "This code expired."
        : `Waiting for approval. This code expires in ${clock(remaining)}.`;
    case "expired":
      return "This code expired.";
    case "denied":
      return "This code was turned down.";
    case "failed":
      return state.message;
    case "approved":
      return "Signing in.";
  }
}

/**
 * The platform this device reports to the server, the only place the app names
 * one. The server's Platform enum has no `xbox`, and released Apple and
 * Android apps cannot decode an enum value they do not know. The app is a web
 * page in the console's WebView2 and plays as the web client does, so `web` is
 * the nearest value. Switch this to `'xbox'` once the server's enum has it and
 * the Apple and Android releases that decode unknown values are out.
 */
export const PLATFORM: Schemas["Platform"] = "web";
