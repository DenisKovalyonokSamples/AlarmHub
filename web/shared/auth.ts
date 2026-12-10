/**
 * Authorization-code + PKCE flow shared by the console and the customer portal.
 *
 * Both applications are public clients of the same identity service and differ only in their client
 * id, scopes and storage prefix, so the flow lives here once. The password never reaches either app:
 * the identity host renders the form and hands back a single-use code.
 */

export type AuthFlowOptions = {
  /** OAuth client registered for this application. */
  clientId: string;
  /** Scopes to request, space separated. */
  scope: string;
  /** Identity host address, read at call time so a runtime config change is honoured. */
  identityUrl: () => string;
  /** Prefix for the session-storage keys, so two apps on one origin cannot collide. */
  storagePrefix: string;
};

export type AuthFlow = {
  /** Sends the browser to the identity host. */
  startSignIn: (returnTo?: string) => Promise<void>;
  /** Completes the callback; resolves to the return path, or null when there is nothing to complete. */
  completeSignIn: () => Promise<string | null>;
  /** Returns the current access token, if any. */
  getToken: () => string | null;
  /** Clears the session. */
  logout: () => void;
};

/** Base64url-encodes raw bytes, which is what PKCE expects. */
function base64UrlEncode(bytes: Uint8Array): string {
  let binary = "";
  for (const byte of bytes) {
    binary += String.fromCharCode(byte);
  }

  return btoa(binary).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

/** Creates a high-entropy verifier and its S256 challenge. */
async function createPkcePair(): Promise<{ verifier: string; challenge: string }> {
  const verifier = base64UrlEncode(crypto.getRandomValues(new Uint8Array(32)));
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(verifier));

  return { verifier, challenge: base64UrlEncode(new Uint8Array(digest)) };
}

/**
 * Builds a flow bound to one client.
 *
 * @param options Client id, scopes and the storage namespace of the application.
 */
export function createAuthFlow(options: AuthFlowOptions): AuthFlow {
  const redirectUri = `${window.location.origin}/auth/callback`;
  const accessTokenKey = `${options.storagePrefix}.access_token`;
  const refreshTokenKey = `${options.storagePrefix}.refresh_token`;
  const verifierKey = `${options.storagePrefix}.pkce_verifier`;
  const stateKey = `${options.storagePrefix}.pkce_state`;

  let completing: Promise<string | null> | null = null;

  async function startSignIn(returnTo = "/"): Promise<void> {
    const { verifier, challenge } = await createPkcePair();
    const state = base64UrlEncode(crypto.getRandomValues(new Uint8Array(16)));

    sessionStorage.setItem(verifierKey, verifier);
    sessionStorage.setItem(stateKey, JSON.stringify({ state, returnTo }));

    const url = new URL(`${options.identityUrl()}/connect/authorize`);
    url.searchParams.set("client_id", options.clientId);
    url.searchParams.set("response_type", "code");
    url.searchParams.set("redirect_uri", redirectUri);
    url.searchParams.set("scope", options.scope);
    url.searchParams.set("state", state);
    url.searchParams.set("code_challenge", challenge);
    url.searchParams.set("code_challenge_method", "S256");

    window.location.assign(url.toString());
  }

  async function exchangeCode(): Promise<string | null> {
    const params = new URLSearchParams(window.location.search);
    const code = params.get("code");
    const state = params.get("state");
    const error = params.get("error");

    if (error) {
      throw new Error(params.get("error_description") ?? error);
    }

    if (!code) {
      return null;
    }

    const verifier = sessionStorage.getItem(verifierKey);
    const stored = sessionStorage.getItem(stateKey);
    const expectedState = stored ? (JSON.parse(stored) as { state: string }).state : null;
    const returnTo = stored ? (JSON.parse(stored) as { returnTo: string }).returnTo : "/";

    // A mismatched state means the response did not come from the request this tab started.
    if (!verifier || !expectedState || state !== expectedState) {
      throw new Error("The sign-in response did not match this session. Start again.");
    }

    const response = await fetch(`${options.identityUrl()}/connect/token`, {
      method: "POST",
      headers: { "Content-Type": "application/x-www-form-urlencoded" },
      body: new URLSearchParams({
        grant_type: "authorization_code",
        code,
        redirect_uri: redirectUri,
        client_id: options.clientId,
        code_verifier: verifier
      })
    });

    if (!response.ok) {
      throw new Error(`Token exchange failed with ${response.status}`);
    }

    const payload = (await response.json()) as { access_token: string; refresh_token?: string };
    sessionStorage.setItem(accessTokenKey, payload.access_token);

    if (payload.refresh_token) {
      sessionStorage.setItem(refreshTokenKey, payload.refresh_token);
    }

    sessionStorage.removeItem(verifierKey);
    sessionStorage.removeItem(stateKey);

    // Drop the code from the address bar: it is single-use, but it should not sit in history either.
    window.history.replaceState({}, document.title, returnTo);

    return returnTo;
  }

  /**
   * The exchange runs once per page load.
   *
   * React StrictMode mounts effects twice in development, and a remount would otherwise redeem the
   * same authorization code again: the second attempt fails and the operator loses the session.
   */
  function completeSignIn(): Promise<string | null> {
    completing ??= exchangeCode().catch((error: unknown) => {
      completing = null;
      throw error;
    });

    return completing;
  }

  function getToken(): string | null {
    return sessionStorage.getItem(accessTokenKey);
  }

  function logout(): void {
    sessionStorage.removeItem(accessTokenKey);
    sessionStorage.removeItem(refreshTokenKey);
  }

  return { startSignIn, completeSignIn, getToken, logout };
}
