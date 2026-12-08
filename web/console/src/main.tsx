import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { App } from "./App";
import { loadRuntimeConfig } from "./config";
import "./styles.css";

// Configuration is loaded before the first render: an address that arrives late would make the first
// request hit the fallback host.
const config = await loadRuntimeConfig();

if (!config.apiBaseUrl) {
  throw new Error("The console could not resolve its API address; check /config.json.");
}

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <App />
  </StrictMode>
);
