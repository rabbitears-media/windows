// Who's watching: the household's profiles, a PIN pad for one that has a PIN.
import { ApiError } from "@rabbit-ears/core";
import { color } from "@rabbit-ears/core/data";
import { possessive } from "@rabbit-ears/core/format";
import { useState, useSyncExternalStore } from "react";
import { monogram, pinError, type Profile } from "../../shared/app/model";
import { ImageOr } from "../../shared/ui/image";
import { Button, FocusGroup, useFocusRef } from "../focus";
import { Icon } from "../icon";
import { useModel } from "../../shared/ui/model-context";
import { useCommand } from "../nav";
import { useReady } from "../../shared/ui/ready";
import { Brand, ErrorLine } from "./page";

/** The server's name; absent until its Health answers, and when the server has none. */
function useServerName(): string | undefined {
  const model = useModel();
  return useSyncExternalStore(
    (l) => model.subscribe(l),
    () => model.health,
  )?.serverName;
}

export function WhoScreen() {
  const model = useModel();
  const serverName = useServerName();
  const [pinFor, setPinFor] = useState<Profile>();
  const [error, setError] = useState<unknown>();
  // The profile whose PIN pad closed, which the list takes focus on as it is drawn anew.
  const [back, setBack] = useState<string>();
  useReady(!pinFor && model.profiles.length > 0 && "who");
  const choose = async (profile: Profile, pin?: string) => {
    setError(undefined);
    try {
      await model.choose(profile, pin);
    } catch (e) {
      if (e instanceof ApiError && e.code === "pin_required") return setPinFor(profile);
      setError(e);
    }
  };
  const ask = (profile?: Profile) => {
    if (!profile) setBack(pinFor?.id);
    setPinFor(profile);
    setError(undefined);
  };
  useCommand(
    "back",
    () => ask(),
    () => !!pinFor,
  );
  if (pinFor)
    return (
      <div className="page who">
        <FocusGroup boundary autoFocus>
          <Face profile={pinFor} size={120} />
          <h1>{`Enter ${possessive(pinFor.name)} PIN`}</h1>
          <PinPad
            locked={error instanceof ApiError && error.code === "pin_locked"}
            onDone={(pin) => choose(pinFor, pin)}
          />
          <ErrorLine message={error ? pinError(error) : undefined} />
          {!error && (
            <p style={{ margin: "32px auto" }}>
              Forgot it? An adult in your household can reset it.
            </p>
          )}
          <Button title="Back" onPress={() => ask()} />
        </FocusGroup>
      </div>
    );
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
            preferred={back ? p.id === back : last ? p.id === last : i === 0}
            onPress={() => (p.hasPin ? ask(p) : choose(p))}
          />
        ))}
      </FocusGroup>
      <ErrorLine message={error ? pinError(error) : undefined} />
      <FocusGroup className="household">
        <span>{`This Xbox is in ${model.householdLabel}.`}</span>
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
      tabIndex={-1}
      role="button"
      aria-label={
        p.profile.hasPin ? `${p.profile.name}, PIN required` : `Watch as ${p.profile.name}`
      }
      data-testid={`profile-${p.profile.name}`}
      className={"profile" + (focused ? " focused" : "")}
      onClick={p.onPress}
    >
      <div className="avatar-wrap">
        <Face profile={p.profile} size={200} />
        {p.profile.hasPin ? (
          <div className="lock-badge">
            <Icon name="lock" size={28} />
          </div>
        ) : null}
      </div>
      <span>{p.profile.name}</span>
    </div>
  );
}

/** A profile's avatar, or its initial on its color. */
export function Face({ profile, size }: { profile: Profile; size: number }) {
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
      <ImageOr path={profile.avatarUrl} fallback={monogram(profile.name)} />
    </div>
  );
}

const KEYS = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "⌫"];

/** Four digits, sent on the fourth; locked, it takes none. */
function PinPad({ locked, onDone }: { locked: boolean; onDone: (pin: string) => void }) {
  const [pin, setPin] = useState("");
  const press = (k: string) => {
    if (k === "⌫") return setPin((p) => p.slice(0, -1));
    const next = (pin + k).slice(0, 4);
    setPin(next.length === 4 ? "" : next);
    if (next.length === 4) onDone(next);
  };
  return (
    <>
      <div className="pin" role="status" aria-label={`${pin.length} of 4 digits entered`}>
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
            disabled={locked}
            onPress={() => press(k)}
          />
        ))}
      </div>
    </>
  );
}
