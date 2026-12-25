// Who's watching: the household's profiles, a PIN pad for one that has a PIN.
import { ApiError, ok } from "@rabbit-ears/core";
import { color } from "@rabbit-ears/core/data";
import { useEffect, useState } from "react";
import type { Profile } from "../../shared/app/model";
import { useImage } from "../../shared/ui/image";
import { Button, FocusGroup, useFocusRef } from "../focus";
import { useModel } from "../model-context";
import { useCommand } from "../nav";
import { useReady } from "../ready";
import { Brand } from "./page";

/** The server's name, read once; absent until it answers, and when the server has none. */
function useServerName(): string | undefined {
  const model = useModel();
  const [name, setName] = useState<string>();
  useEffect(() => {
    let live = true;
    Promise.resolve()
      .then(() => ok(model.api.GET("/health")))
      .then((h) => live && setName(h.serverName))
      .catch(() => {});
    return () => {
      live = false;
    };
  }, [model]);
  return name;
}

export function WhoScreen() {
  const model = useModel();
  const serverName = useServerName();
  const [pinFor, setPinFor] = useState<Profile>();
  const [error, setError] = useState<string>();
  useReady(!pinFor && model.profiles.length > 0 && "who");
  const choose = async (profile: Profile, pin?: string) => {
    setError(undefined);
    try {
      await model.choose(profile, pin);
    } catch (e) {
      if (e instanceof ApiError && e.code === "pin_required") return setPinFor(profile);
      setError(pinError(e));
    }
  };
  useCommand("back", () => {
    if (!pinFor) return false;
    setPinFor(undefined);
  });
  if (pinFor)
    return (
      <div className="page who">
        <FocusGroup boundary autoFocus>
          <Face profile={pinFor} size={120} />
          <h1>{`Enter ${pinFor.name}’s PIN`}</h1>
          <PinPad onDone={(pin) => choose(pinFor, pin)} />
          <p style={{ margin: "32px auto", color: error ? "var(--accent)" : undefined }}>
            {error ?? "Forgot it? An adult in your household can reset it."}
          </p>
          <Button title="Back" onPress={() => setPinFor(undefined)} />
        </FocusGroup>
      </div>
    );
  const household = model.me?.household?.name;
  const last = model.lastProfile;
  return (
    <div className="page who">
      <Brand name={serverName} />
      <h1>Who’s watching?</h1>
      <FocusGroup className="profiles" autoFocus>
        {model.profiles.map((p, i) => (
          <ProfileTile
            key={p.id}
            profile={p}
            preferred={last ? p.id === last : i === 0}
            onPress={() => (p.hasPin ? setPinFor(p) : choose(p))}
          />
        ))}
      </FocusGroup>
      {error && <div className="error">{error}</div>}
      <FocusGroup className="household">
        <span>{`This Xbox is in ${household ? `${household}’s` : "your"} household.`}</span>
        <Button title="Sign in as someone else" onPress={() => model.signOut()} />
      </FocusGroup>
    </div>
  );
}

function ProfileTile(p: { profile: Profile; preferred: boolean; onPress(): void }) {
  const { ref: fref, focused } = useFocusRef({ onPress: p.onPress, autoFocus: p.preferred });
  return (
    <div
      ref={fref}
      role="button"
      aria-label={`Watch as ${p.profile.name}`}
      data-testid={`profile-${p.profile.name}`}
      className={"profile" + (focused ? " focused" : "")}
      onClick={p.onPress}
    >
      <Face profile={p.profile} size={200} />
      <span>{p.profile.name}</span>
    </div>
  );
}

function pinError(e: unknown): string {
  if (e instanceof ApiError && e.code === "pin_locked")
    return "Too many wrong PINs. Try again later.";
  if (e instanceof ApiError && e.status === 403) return "That PIN isn’t right.";
  return String(e);
}

/** A profile's avatar, or its initial on its color. */
export function Face({ profile, size }: { profile: Profile; size: number }) {
  const model = useModel();
  const src = useImage(model, profile.avatarUrl);
  return (
    <div
      className="avatar"
      style={{
        width: size,
        height: size,
        fontSize: size * 0.48,
        margin: "0 auto",
        background: profile.color ?? color(profile.id),
      }}
    >
      {src ? <img src={src} alt="" /> : profile.name.slice(0, 1).toUpperCase()}
    </div>
  );
}

const KEYS = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "⌫"];

/** Four digits, sent on the fourth. */
function PinPad({ onDone }: { onDone: (pin: string) => void }) {
  const [pin, setPin] = useState("");
  const press = (k: string) => {
    if (k === "⌫") return setPin((p) => p.slice(0, -1));
    const next = (pin + k).slice(0, 4);
    setPin(next.length === 4 ? "" : next);
    if (next.length === 4) onDone(next);
  };
  return (
    <>
      <div className="pin" aria-label={`${pin.length} of 4 digits entered`}>
        {[0, 1, 2, 3].map((i) => (
          <div key={i} className="pin-digit">
            {i < pin.length ? "•" : ""}
          </div>
        ))}
      </div>
      <div className="keypad">
        {KEYS.map((k) => (
          <Button
            key={k}
            title={k}
            label={k === "⌫" ? "Delete" : k}
            autoFocus={k === "1"}
            onPress={() => press(k)}
          />
        ))}
      </div>
    </>
  );
}
