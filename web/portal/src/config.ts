/**
 * Runtime configuration for the customer portal.
 *
 * Same idea as in the console: the bundle is built once and `/config.json` decides which API and
 * identity host it talks to, so the same artifacts serve development and any deployed environment.
 */

export type RuntimeConfig = {
  apiBaseUrl: string;
  identityUrl: string;
};

const DEFAULTS: RuntimeConfig = {
  apiBaseUrl: "http://localhost:5080",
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
        identityUrl: payload.identityUrl ?? DEFAULTS.identityUrl
      };
    }
  } catch {
    // A missing file is normal in development; the defaults above are the local stack.
  }

  return current;
}
