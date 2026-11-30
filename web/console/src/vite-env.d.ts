/// <reference types="vite/client" />

/**
 * Environment variables the console reads at build time.
 *
 * Declaring them here turns a typo in `import.meta.env.VITE_IDENTITY_URL` into a compile error
 * instead of a silently undefined value at runtime.
 */
interface ImportMetaEnv {
  /** Base URL of the identity service. Defaults to the local compose port when unset. */
  readonly VITE_IDENTITY_URL?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
