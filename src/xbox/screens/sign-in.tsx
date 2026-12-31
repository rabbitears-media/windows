// Linking with a code an adult approves elsewhere, as every TV client signs
// in; a password is the way out where no other device is at hand.
import { useEffect, useState } from "react";
import { codeParts, linkAddress, linkStatus, runLink, type LinkState } from "../../shared/app/link";
import { host } from "../../shared/app/mismatch";
import type { Found } from "../../shared/app/server";
import { serverImage } from "../../shared/ui/image";
import { Button, Field, FocusGroup } from "../focus";
import { useModel } from "../../shared/ui/model-context";
import { useCommand } from "../nav";
import { useReady } from "../../shared/ui/ready";
import { Brand, ErrorLine, Page } from "./page";

// The link runs here, not in LinkView, so a look at the password sign-in keeps its code: a device
// can't withdraw a link, and the server refuses more than a few pending at once.
export function SignInScreen({ found }: { found: Found }) {
  const model = useModel();
  const [password, setPassword] = useState(false);
  const [state, setState] = useState<LinkState>({ kind: "starting" });
  const [attempt, setAttempt] = useState(0);
  const [qr, setQr] = useState<{ id: string; src: string }>();
  useEffect(
    () =>
      runLink({
        api: model.anonymous(found),
        base: found.base,
        deviceName: model.deviceName,
        mismatch: (refusal) => model.mismatch(found.base, refusal),
        onState: (s) => {
          setState(s);
          if (s.kind === "waiting")
            serverImage(s.qr, model.fetch)
              .then((src) => setQr({ id: s.link.id, src }))
              .catch(() => {});
          if (s.kind === "approved")
            model.linked(found, s.signIn).catch((e) => model.fail("sign-in.link", e, String(e)));
        },
      }),
    [model, found, attempt],
  );
  return password ? (
    <PasswordView found={found} back={() => setPassword(false)} />
  ) : (
    <LinkView
      found={found}
      state={state}
      qr={state.kind === "waiting" && qr?.id === state.link.id ? qr.src : undefined}
      renew={() => setAttempt((n) => n + 1)}
      password={() => setPassword(true)}
    />
  );
}

function LinkView(p: {
  found: Found;
  state: LinkState;
  /** The QR image of the code shown, once it has come. */
  qr?: string;
  renew(): void;
  password(): void;
}) {
  const { found, state, qr } = p;
  const model = useModel();
  useCommand("back", () => {
    model.signOut();
  });
  useReady(state.kind === "waiting" && `link ${state.link.code}`);
  const expires = state.kind === "waiting" ? new Date(state.link.expiresAt).getTime() : undefined;
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    if (expires === undefined) return;
    const timer = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(timer);
  }, [expires]);
  const code = state.kind === "waiting" ? codeParts(state.link.code) : undefined;
  const live =
    state.kind === "starting" ||
    state.kind === "approved" ||
    (expires !== undefined && expires > now);
  const status = linkStatus(state, expires === undefined ? undefined : (expires - now) / 1000);
  return (
    <div className="page">
      <Brand name={found.health.serverName} />
      <div className="link">
        <div>
          <h1>Link this Xbox</h1>
          <div className="step">
            <span className="step-number">1</span>
            <span>
              Scan the code, or open <b>{linkAddress(found.base, found.health.publicUrl)}</b>
            </span>
          </div>
          <div className="step">
            <span className="step-number">2</span>
            <span>Sign in as an adult in your household</span>
          </div>
          <div className="step">
            <span className="step-number">3</span>
            <span>Enter this code</span>
          </div>
          <div className="code" role="status" aria-label={code && `Code ${code.join("")}`}>
            {code && <span data-testid="link-code">{code[0]}</span>}
            {code?.[1] && (
              <>
                <span className="code-dash" />
                <span>{code[1]}</span>
              </>
            )}
          </div>
        </div>
        <div className="qr" style={{ opacity: state.kind === "waiting" ? 1 : 0.2 }}>
          {qr && <img src={qr} alt="Code to scan" />}
        </div>
      </div>
      <div className="status" hidden={!live}>
        {live && status}
      </div>
      <ErrorLine message={live ? undefined : status} />
      <FocusGroup className="row" autoFocus>
        {!live && <Button title="Get a new code" onPress={p.renew} />}
        <Button title="Sign in with a password instead" autoFocus onPress={p.password} />
        <Button title="Choose another server" onPress={() => model.signOut()} />
      </FocusGroup>
    </div>
  );
}

function PasswordView({ found, back }: { found: Found; back: () => void }) {
  const model = useModel();
  const [email, setEmail] = useState("");
  const [secret, setSecret] = useState("");
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const name = found.health.serverName || "Rabbit Ears";
  useReady("password");
  useCommand("back", back);
  const signIn = async () => {
    if (busy || !email || !secret) return;
    setBusy(true);
    setError(undefined);
    try {
      await model.signInWithPassword(found, email.trim(), secret);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setBusy(false);
    }
  };
  return (
    <Page title={`Sign in to ${name}`} name={name} error={error}>
      <p>Server {host(found.base)}</p>
      <FocusGroup autoFocus>
        <div className="field-label">Email</div>
        <Field label="Email" value={email} onChange={setEmail} placeholder="Email" type="email" />
        <div className="field-label">Password</div>
        <Field
          label="Password"
          value={secret}
          onChange={setSecret}
          onSubmit={signIn}
          placeholder="Password"
          secret
        />
        <div className="row">
          <Button
            title={busy ? "Signing in…" : "Sign in"}
            primary
            onPress={signIn}
            disabled={busy || !email || !secret}
          />
        </div>
        <div className="row">
          <Button title="Link with a code instead" onPress={back} />
        </div>
      </FocusGroup>
    </Page>
  );
}
