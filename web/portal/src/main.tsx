import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { App } from "./App";
import { loadRuntimeConfig } from "./config";
import "./styles.css";

// Configuration is loaded before the first render: an address that arrives late would make the first
// request hit the fallback host. The promise is handled in an IIFE instead of top-level await so the
// bundle keeps the default browser target.
void loadRuntimeConfig().then((runtimeConfig) => {
  const root = createRoot(document.getElementById("root")!);

  if (!runtimeConfig.apiBaseUrl) {
    root.render(<p className="error">The portal could not resolve its API address; check /config.json.</p>);
    return;
  }

  root.render(
    <StrictMode>
      <App />
    </StrictMode>
  );
});
