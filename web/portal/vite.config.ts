import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// The customer portal runs on its own origin so the identity service can issue a token with the
// portal scopes only; the API allows both origins through CORS.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5174,
    strictPort: true,
    watch: {
      ignored: ["**/.git/**", "**/node_modules/**", "**/*.tmpdir/**", "**/*.tmp"]
    }
  }
});
