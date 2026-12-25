// Who's watching: the household's profiles, and a PIN for one that has a PIN.
import { ApiError } from "@rabbit-ears/core";
import { color } from "@rabbit-ears/core/data";
import { useState, type FormEvent } from "react";
import type { Profile } from "../../shared/app/model";
import { useImage } from "../../shared/ui/image";
import { useModel } from "../../shared/ui/model-context";
import { useReady } from "../../shared/ui/ready";

export function Avatar({ profile, size }: { profile: Profile; size: number }) {
  const model = useModel();
  const src = useImage(model, profile.avatarUrl);
  return (
    <span
      className="avatar"
      style={{
        width: size,
        height: size,
        fontSize: size * 0.45,
        background: profile.color ?? color(profile.id),
      }}
    >
      {src ? <img src={src} alt="" /> : profile.name.slice(0, 1).toUpperCase()}
    </span>
  );
}

export function WhoView() {
  const model = useModel();
  const [pinFor, setPinFor] = useState<Profile>();
  const [pin, setPin] = useState("");
  const [error, setError] = useState<string>();
  useReady(!pinFor && model.profiles.length > 0 && "who");
  const choose = async (profile: Profile, code?: string) => {
    setError(undefined);
    try {
      await model.choose(profile, code);
    } catch (e) {
      if (e instanceof ApiError && e.code === "pin_required") return setPinFor(profile);
      setError(e instanceof ApiError && e.status === 403 ? "That PIN isn’t right." : String(e));
      setPin("");
    }
  };
  const submit = (e: FormEvent) => {
    e.preventDefault();
    if (pinFor && pin.length === 4) void choose(pinFor, pin);
  };
  const household = model.me?.household?.name;
  return (
    <div className="center who">
      <h1>Who’s watching?</h1>
      <div className="profiles">
        {model.profiles.map((p) => (
          <button
            key={p.id}
            className="profile"
            data-testid={`profile-${p.name}`}
            onClick={() => (p.hasPin ? setPinFor(p) : choose(p))}
          >
            <Avatar profile={p} size={112} />
            <span>{p.name}</span>
          </button>
        ))}
      </div>
      {pinFor && (
        <form className="card pin" onSubmit={submit}>
          <h2>{`Enter ${pinFor.name}’s PIN`}</h2>
          <input
            className="input"
            aria-label="PIN"
            inputMode="numeric"
            type="password"
            maxLength={4}
            autoFocus
            value={pin}
            onChange={(e) => setPin(e.target.value.replace(/\D/g, ""))}
          />
          <p className={error ? "error" : undefined}>
            {error ?? "Forgot it? An adult in your household can reset it."}
          </p>
          <div className="actions">
            <button type="button" onClick={() => setPinFor(undefined)}>
              Cancel
            </button>
            <button className="primary" type="submit" disabled={pin.length !== 4}>
              Continue
            </button>
          </div>
        </form>
      )}
      {!pinFor && error && <p className="error">{error}</p>}
      <p className="household">
        {`This device is in ${household ? `${household}’s` : "your"} household.`}{" "}
        <button className="link" onClick={() => model.signOut()}>
          Not you? Sign in as someone else
        </button>
      </p>
    </div>
  );
}
