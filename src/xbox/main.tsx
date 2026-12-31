import { createRoot } from "react-dom/client";
import { AppModel } from "../shared/app/model";
import { DEVICE_MODEL, hostFetch, keepAwake } from "../shared/platform/host";
import { appReporter } from "../shared/platform/report";
import { localStore } from "../shared/platform/storage";
import { App } from "./app";
import { startFocus } from "./focus";
import { ModelProvider } from "../shared/ui/model-context";
import "./theme.css";

// The shell keeps its keep-awake across a reload of the page, as after a crash during playback.
keepAwake(false);
startFocus();
const model = new AppModel({
  storage: localStore(),
  reporter: appReporter(),
  fetch: hostFetch(),
  deviceModel: DEVICE_MODEL,
  client: "xbox",
});
createRoot(document.getElementById("root")!).render(
  <ModelProvider model={model}>
    <App />
  </ModelProvider>,
);
