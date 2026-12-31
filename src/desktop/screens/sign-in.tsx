// Signing in, on one card as on the Mac: the server, checked when its field is
// left or Enter is pressed, then email and password. A server that answers only
// plain http waits on a warning first.
import type { Schemas } from "@rabbit-ears/core";
import { useRef, useState, type FormEvent, type ReactNode } from "react";
import { householdChoiceLabel } from "../../shared/app/household-choice";
import { host, mismatchDetail, mismatchTitle, type Mismatch } from "../../shared/app/mismatch";
import { findServer, type Found } from "../../shared/app/server";
import { useModel } from "../../shared/ui/model-context";
import { useReady } from "../../shared/ui/ready";
import { ErrorLine } from "../ui";

function Card({ children }: { children: ReactNode }) {
  return (
    <div className="center">
      <div className="card">{children}</div>
    </div>
  );
}

export function SignInView({ found }: { found?: Found }) {
  const model = useModel();
  const [address, setAddress] = useState(found ? host(found.base) : model.serverField);
  const [checking, setChecking] = useState(false);
  const [note, setNote] = useState<string>();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  useReady(found ? "sign-in" : "server");
  const typed = address.trim();
  const edited = !found || host(found.base) !== typed;
  // A check overtaken by a newer one answers into nothing.
  const latest = useRef(0);
  const check = async () => {
    if (!typed || !edited) return;
    const mine = ++latest.current;
    setChecking(true);
    setNote(undefined);
    try {
      const next = await findServer(typed, model.fetch);
      if (mine !== latest.current) return;
      setAddress(host(next.base));
      model.chose(next);
    } catch (e) {
      if (mine === latest.current) setNote(e instanceof Error ? e.message : String(e));
    } finally {
      if (mine === latest.current) setChecking(false);
    }
  };
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if (!found || edited) return check();
    setBusy(true);
    setError(undefined);
    try {
      await model.signInWithPassword(found, email.trim(), password);
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
      setBusy(false);
    }
  };
  const plain = found && !found.encrypted;
  return (
    <Card>
      <form onSubmit={submit}>
        <h1>Sign in to {found?.health.serverName || "Rabbit Ears"}</h1>
        <label>
          <span>Server</span>
          <div className="input prefixed">
            <span className={plain ? "prefix plain" : "prefix"}>
              {plain ? "http://" : "https://"}
            </span>
            <input
              aria-label="Server"
              value={address}
              placeholder="media.example.com"
              autoFocus={!found}
              spellCheck={false}
              onChange={(e) => setAddress(e.target.value)}
              onBlur={check}
            />
          </div>
          {checking && <small role="status">Checking {address}…</small>}
          <ErrorLine as="small" message={note} />
        </label>
        <label>
          <span>Email</span>
          <input
            className="input"
            aria-label="Email"
            type="email"
            autoComplete="username"
            autoFocus={!!found}
            value={email}
            onChange={(e) => setEmail(e.target.value)}
          />
        </label>
        <label>
          <span>Password</span>
          <input
            className="input"
            aria-label="Password"
            type="password"
            autoComplete="current-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        </label>
        <ErrorLine message={error} />
        <button className="primary wide" type="submit" disabled={busy || checking || !typed}>
          {busy ? "Signing in…" : "Sign in"}
        </button>
      </form>
    </Card>
  );
}

/** The server answered the launch with what this build can't use: which side to update. */
export function MismatchView({ mismatch }: { mismatch: Mismatch }) {
  const model = useModel();
  useReady("mismatched");
  return (
    <Card>
      <h1>{mismatchTitle(mismatch)}</h1>
      <p>{mismatchDetail(mismatch)}</p>
      <div className="actions">
        <button onClick={() => model.signOut()}>Sign out</button>
        <button className="primary" autoFocus onClick={() => model.retry()}>
          Try again
        </button>
      </div>
    </Card>
  );
}

export function UnencryptedView({ found }: { found: Found }) {
  const model = useModel();
  useReady("unencrypted");
  const name = found.health.serverName || "Rabbit Ears";
  return (
    <Card>
      <h1>This connection isn’t encrypted</h1>
      <p>
        {name} at {host(found.base)} answers only over plain HTTP. Anyone on this network could read
        your password and see what you watch.
      </p>
      <div className="actions">
        <button onClick={() => model.accept(found)}>Connect without encryption</button>
        <button className="primary" autoFocus onClick={() => model.decline(found)}>
          Cancel
        </button>
      </div>
    </Card>
  );
}

export function HouseholdView({ households }: { households: Schemas["HouseholdChoice"][] }) {
  const model = useModel();
  const [error, setError] = useState<string>();
  useReady("household");
  return (
    <Card>
      <h1>Which household is this device in?</h1>
      <p>Its profiles show on Who’s watching.</p>
      <div className="actions column">
        {households.map((h, i) => (
          <button
            key={h.id}
            onClick={() =>
              model
                .chooseHousehold(h)
                .catch((e) => setError(e instanceof Error ? e.message : String(e)))
            }
          >
            {householdChoiceLabel(h.name, i)}
          </button>
        ))}
      </div>
      <ErrorLine message={error} />
    </Card>
  );
}
