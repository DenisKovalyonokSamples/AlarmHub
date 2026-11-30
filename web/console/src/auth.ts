/**
 * Sign-in for the operations console.
 *
 * The console is a public client of the identity service: it cannot keep a secret, so it uses the
 * authorization-code flow with PKCE. The identity host renders the sign-in form itself, which means
 * the operator password never reaches this application.
 *
 * The flow in three steps:
 *   1. `startSignIn()` generates a verifier, stores it, and sends the browser to /connect/authorize.
 *   2. The identity host redirects back to /auth/callback with a code.
 *   3. `completeSignIn()` exchanges the code (plus the verifier) for tokens and clears the URL.
 */

const IDENTITY = import.meta.env.VITE_IDENTITY_URL ?? "http://localhost:5082";
const CLIENT_ID = "alarmhub-console-spa";
const SCOPE = "openid alarms.read alarms.write offline_access";
const REDIRECT_URI = `${window.location.origin}/auth/callback`;

const ACCESS_TOKEN_KEY = "alarmhub.access_token";
const REFRESH_TOKEN_KEY = "alarmhub.refresh_token";
const VERIFIER_KEY = "alarmhub.pkce_verifier";
const STATE_KEY = "alarmhub.pkce_state";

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
 * Sends the browser to the identity host.
 *
 * Nothing is fetched here on purpose: a redirect is the only way to show the hosted form, and it
 * keeps this application out of the credential path entirely.
 */
export async function startSignIn(returnTo = "/"): Promise<void> {
  const { verifier, challenge } = await createPkcePair();
  const state = base64UrlEncode(crypto.getRandomValues(new Uint8Array(16)));

  sessionStorage.setItem(VERIFIER_KEY, verifier);
  sessionStorage.setItem(STATE_KEY, JSON.stringify({ state, returnTo }));

  const url = new URL(`${IDENTITY}/connect/authorize`);
  url.searchParams.set("client_id", CLIENT_ID);
  url.searchParams.set("response_type", "code");
  url.searchParams.set("redirect_uri", REDIRECT_URI);
  url.searchParams.set("scope", SCOPE);
  url.searchParams.set("state", state);
  url.searchParams.set("code_challenge", challenge);
  url.searchParams.set("code_challenge_method", "S256");

  window.location.assign(url.toString());
}

/**
 * Completes the sign-in after the identity host redirected back.
 *
 * Returns the path the operator was heading to, or `null` when there was nothing to complete, so the
 * caller can tell "no callback" apart from "callback failed".
 */
/**
 * The exchange runs once per page load.
 *
 * React StrictMode mounts effects twice in development, and a remount would otherwise redeem the
 * same authorization code again: the second attempt fails and the operator loses the session.
 */
let completing: Promise<string | null> | null = null;

function finishSignInOnce(): Promise<string | null> {
    completing ??= exchangeCode().catch((error: unknown) => {
        completing = null;
        throw error;
    });

    return completing;
}

/** Exchanges the authorization code; safe to call more than once per page load. */
export function completeSignIn(): Promise<string | null> {
    return finishSignInOnce();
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

  const verifier = sessionStorage.getItem(VERIFIER_KEY);
  const stored = sessionStorage.getItem(STATE_KEY);
  const expectedState = stored ? (JSON.parse(stored) as { state: string }).state : null;
  const returnTo = stored ? (JSON.parse(stored) as { returnTo: string }).returnTo : "/";

  // A mismatched state means the response did not come from the request this tab started.
  if (!verifier || !expectedState || state !== expectedState) {
    throw new Error("The sign-in response did not match this session. Start again.");
  }

  const body = new URLSearchParams({
    grant_type: "authorization_code",
    code,
    redirect_uri: REDIRECT_URI,
    client_id: CLIENT_ID,
    code_verifier: verifier
  });

  const response = await fetch(`${IDENTITY}/connect/token`, {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body
  });

  if (!response.ok) {
    throw new Error(`Token exchange failed with ${response.status}`);
  }

  const payload = (await response.json()) as { access_token: string; refresh_token?: string };
  sessionStorage.setItem(ACCESS_TOKEN_KEY, payload.access_token);

  if (payload.refresh_token) {
    sessionStorage.setItem(REFRESH_TOKEN_KEY, payload.refresh_token);
  }

  sessionStorage.removeItem(VERIFIER_KEY);
  sessionStorage.removeItem(STATE_KEY);

  // Drop the code from the address bar: it is single-use, but it should not sit in history either.
  window.history.replaceState({}, document.title, returnTo);

  return returnTo;
}

/** Returns the current access token, if any. */
export function getToken(): string | null {
  return sessionStorage.getItem(ACCESS_TOKEN_KEY);
}

/** Clears the session. */
export function logout(): void {
  sessionStorage.removeItem(ACCESS_TOKEN_KEY);
  sessionStorage.removeItem(REFRESH_TOKEN_KEY);
}
