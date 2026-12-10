import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// The console talks to the identity service (token) and the processing service (incidents).
// Both allow http://localhost:5173 through CORS in development.
export default defineConfig({
  plugins: [react()],
  server: {
    // The auth flow lives in web/shared, one level above this app root.
    fs: {
      allow: [".."]
    },
    port: 5173,
    strictPort: true,
    watch: {
      // Editor/agent atomic writes create short-lived *.tmpdir folders; watching them
      // crashes chokidar with EBUSY on Windows, so they are ignored explicitly.
      ignored: ["**/.git/**", "**/node_modules/**", "**/*.tmpdir/**", "**/*.tmp"]
    }
  }
});
