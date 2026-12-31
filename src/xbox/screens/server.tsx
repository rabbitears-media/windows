import { useState } from "react";
import { mismatchDetail, mismatchTitle } from "../../shared/app/mismatch";
import { findServer } from "../../shared/app/server";
import { Button, Field, FocusGroup } from "../focus";
import { useModel } from "../../shared/ui/model-context";
import { useCommand } from "../nav";
import { useReady } from "../../shared/ui/ready";
import { Page } from "./page";

export function ServerScreen() {
  const model = useModel();
  const [address, setAddress] = useState(model.serverField);
  const [checking, setChecking] = useState(false);
  const [error, setError] = useState<string>();
  useReady("server");
  const check = async () => {
    if (checking || !address.trim()) return;
    setChecking(true);
    setError(undefined);
    try {
      model.chose(await findServer(address, model.fetch));
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e));
    } finally {
      setChecking(false);
    }
  };
  return (
    <Page title="Choose your server" error={error}>
      <p>This Xbox can’t search the network. Enter your server’s address.</p>
      <FocusGroup autoFocus>
        <Field
          label="Server address"
          value={address}
          onChange={setAddress}
          onSubmit={check}
          placeholder="media.example.com"
          type="url"
        />
        <div className="row">
          <Button
            title={checking ? `Checking ${address}…` : "Check address"}
            onPress={check}
            disabled={checking || !address.trim()}
          />
        </div>
      </FocusGroup>
    </Page>
  );
}

/** The server answered the launch with what this build can't use: which side to update. */
export function MismatchScreen() {
  const model = useModel();
  const phase = model.phase;
  useReady(phase.kind === "mismatched" && "mismatched");
  if (phase.kind !== "mismatched") return null;
  return (
    <Page title={mismatchTitle(phase.mismatch)}>
      <p>{mismatchDetail(phase.mismatch)}</p>
      <FocusGroup className="row" autoFocus>
        <Button title="Try again" autoFocus onPress={() => model.retry()} />
        <Button title="Sign out" onPress={() => model.signOut()} />
      </FocusGroup>
    </Page>
  );
}

export function UnencryptedScreen() {
  const model = useModel();
  const phase = model.phase;
  useReady(phase.kind === "unencrypted" && "unencrypted");
  useCommand("back", () => {
    if (phase.kind === "unencrypted") model.decline(phase.found);
  });
  if (phase.kind !== "unencrypted") return null;
  return (
    <Page title="This connection isn’t encrypted" name={phase.found.health.serverName}>
      <p>
        {`${phase.found.base} answers only without encryption. Anyone on this network could read what this TV sends, your password among it.`}
      </p>
      <FocusGroup className="row">
        <Button title="Use it anyway" onPress={() => model.accept(phase.found)} />
        <Button
          title="Choose another server"
          autoFocus
          onPress={() => model.decline(phase.found)}
        />
      </FocusGroup>
    </Page>
  );
}
