/**
 * Runtime configuration for the operations console.
 *
 * The addresses are read from `/config.json` when the page loads, so one build of this bundle can be
 * deployed against a local stack, a staging environment or a customer tenant. `import.meta.env` stays
 * as the development fallback for `npm run dev`, and the last resort is localhost so a fresh checkout
 * works without any setup.
 *
 * The file is fetched with `no-store` on purpose: a stale address must never be cached by the browser.
 */

export type RuntimeConfig = {
  apiBaseUrl: string;
  processingBaseUrl: string;
  notificationsBaseUrl: string;
  identityUrl: string;
};

const DEFAULTS: RuntimeConfig = {
  apiBaseUrl: "http://localhost:5080",
  processingBaseUrl: "http://localhost:5083",
  notificationsBaseUrl: "http://localhost:5084",
  identityUrl: "http://localhost:5082"
};

let current: RuntimeConfig = DEFAULTS;

/** Configuration the rest of the application reads. */
export function config(): RuntimeConfig {
  return current;
}

/** Loads `/config.json`; keeps the defaults when the file is missing or unreadable. */
export async function loadRuntimeConfig(): Promise<RuntimeConfig> {
  try {
    const response = await fetch("/config.json", { cache: "no-store" });

    if (response.ok) {
      const payload = (await response.json()) as Partial<RuntimeConfig>;

      current = {
        apiBaseUrl: payload.apiBaseUrl ?? DEFAULTS.apiBaseUrl,
        processingBaseUrl: payload.processingBaseUrl ?? DEFAULTS.processingBaseUrl,
        notificationsBaseUrl: payload.notificationsBaseUrl ?? DEFAULTS.notificationsBaseUrl,
        identityUrl: payload.identityUrl ?? DEFAULTS.identityUrl
      };
    }
  } catch {
    // A missing file is normal in development; the defaults above are the local stack.
  }

  return current;
}
