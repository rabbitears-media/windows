// Who's watching: the household's profiles, and a PIN for one that has a PIN.
import { ApiError } from "@rabbit-ears/core";
import { color } from "@rabbit-ears/core/data";
import { possessive } from "@rabbit-ears/core/format";
import { Lock } from "lucide-static";
import { useRef, useState } from "react";
import { pinError, type Profile } from "../../shared/app/model";
import { ImageOr } from "../../shared/ui/image";
import { useModel } from "../../shared/ui/model-context";
import { useReady } from "../../shared/ui/ready";
import { ErrorLine, Svg } from "../ui";

export function Avatar({ profile, size }: { profile: Profile; size: number }) {
  return (
    <span
      className="avatar"
      aria-hidden="true"
      style={{
        width: size,
        height: size,
        fontSize: size * 0.45,
        background: profile.color ?? color(profile.id),
      }}
    >
      <ImageOr path={profile.avatarUrl} fallback={profile.name.slice(0, 1).toUpperCase()} />
    </span>
  );
}

export function WhoView() {
  const model = useModel();
  const [pinFor, setPinFor] = useState(() =>
    model.phase.kind === "who" ? model.phase.pin : undefined,
  );
  const [pin, setPin] = useState("");
  const [error, setError] = useState<unknown>();
  const buttons = useRef(new Map<string, HTMLButtonElement>());
  useReady(!pinFor && model.profiles.length > 0 && "who");
  const choose = async (profile: Profile, code?: string) => {
    setError(undefined);
    try {
      await model.choose(profile, code);
    } catch (e) {
      if (e instanceof ApiError && e.code === "pin_required") return setPinFor(profile);
      setError(e);
      setPin("");
    }
  };
  const ask = (profile?: Profile) => {
    // The card goes with the profile's button, which takes focus back.
    if (!profile && pinFor) buttons.current.get(pinFor.id)?.focus();
    setPinFor(profile);
    setPin("");
    setError(undefined);
  };
  const type = (text: string) => {
    if (error instanceof ApiError && error.code === "pin_locked") return;
    const digits = text.replace(/\D/g, "");
    setPin(digits);
    if (pinFor && digits.length === 4) void choose(pinFor, digits);
  };
  return (
    <div className="center who">
      <h1>Who’s watching?</h1>
      <div className="profiles">
        {model.profiles.map((p) => (
          <button
            key={p.id}
            ref={(b) => void (b ? buttons.current.set(p.id, b) : buttons.current.delete(p.id))}
            className="profile"
            data-testid={`profile-${p.name}`}
            aria-label={p.hasPin ? `${p.name}, PIN required` : undefined}
            onClick={() => (p.hasPin ? ask(p) : choose(p))}
          >
            <span className="avatar-wrap">
              <Avatar profile={p} size={112} />
              {p.hasPin && (
                <span className="lock-badge">
                  <Svg svg={Lock} size={14} />
                </span>
              )}
            </span>
            <span>{p.name}</span>
          </button>
        ))}
      </div>
      {pinFor && (
        <div className="card pin" key={pinFor.id} onKeyDown={(e) => e.key === "Escape" && ask()}>
          <h2>{`Enter ${possessive(pinFor.name)} PIN`}</h2>
          <input
            className="input"
            aria-label="PIN"
            inputMode="numeric"
            type="password"
            maxLength={4}
            autoFocus
            value={pin}
            onChange={(e) => type(e.target.value)}
          />
          {!error && <p>Forgot it? An adult in your household can reset it.</p>}
          <ErrorLine message={error ? pinError(error) : undefined} />
          <div className="actions">
            <button onClick={() => ask()}>Cancel</button>
          </div>
        </div>
      )}
      <ErrorLine message={!pinFor && error ? pinError(error) : undefined} />
      <p className="household">
        {`This device is in ${model.householdLabel}.`}{" "}
        <button className="link" onClick={() => model.signOut()}>
          Not you? Sign in as someone else
        </button>
      </p>
    </div>
  );
}
