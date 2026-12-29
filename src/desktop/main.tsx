import { Reporter } from "@rabbit-ears/core/report";
import { createRoot } from "react-dom/client";
import { AppModel } from "../shared/app/model";
import { hostFetch } from "../shared/platform/host";
import { localStore } from "../shared/platform/storage";
import { ModelProvider } from "../shared/ui/model-context";
import { App } from "./app";
import "./theme.css";

const model = new AppModel({
  storage: localStore(),
  reporter: new Reporter(),
  fetch: hostFetch(),
  deviceModel: "Windows",
  client: "windows",
});
createRoot(document.getElementById("root")!).render(
  <ModelProvider model={model}>
    <App />
  </ModelProvider>,
);
