import { Reporter } from "@rabbit-ears/core/report";
import { createRoot } from "react-dom/client";
import { AppModel } from "../shared/app/model";
import { DEVICE_MODEL, hostFetch } from "../shared/platform/host";
import { localStore } from "../shared/platform/storage";
import { App } from "./app";
import { startFocus } from "./focus";
import { ModelProvider } from "./model-context";
import "./theme.css";

startFocus();
const model = new AppModel({
  storage: localStore(),
  reporter: new Reporter(),
  fetch: hostFetch(),
  deviceModel: DEVICE_MODEL,
});
createRoot(document.getElementById("root")!).render(
  <ModelProvider model={model}>
    <App />
  </ModelProvider>,
);
