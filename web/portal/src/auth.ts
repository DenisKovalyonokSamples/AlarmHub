/**
 * Authorization-code + PKCE flow for the customer portal.
 *
 * The portal is a public client with its own identity registration and only the portal scopes, so a
 * customer token can never reach the operations endpoints.
 */

import { config } from "./config";

// The address comes from /config.json at runtime.
const CLIENT_ID = "alarmhub-portal-spa";
const REDIRECT_URI = `${window.location.origin}/auth/callback`;
const SCOPE = "portal.read portal.write offline_access";

const VERIFIER_KEY = "alarmhub.portal.verifier";
const STATE_KEY = "alarmhub.portal.state";
const TOKEN_KEY = "alarmhub.portal.token";

function base64Url(bytes: Uint8Array): string {
  return btoa(String.fromCharCode(...bytes))
    .replace(/\+/g, "-")
    .replace(/\//g, "_")
    .replace(/=+$/, "");
}

function randomVerifier(): string {
  return base64Url(crypto.getRandomValues(new Uint8Array(32)));
}

async function challengeFor(verifier: string): Promise<string> {
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(verifier));
  return base64Url(new Uint8Array(digest));
}

/** Sends the browser to the identity host, which renders the sign-in form. */
export async function startSignIn(): Promise<void> {
  const verifier = randomVerifier();
  const state = base64Url(crypto.getRandomValues(new Uint8Array(16)));

  sessionStorage.setItem(VERIFIER_KEY, verifier);
  sessionStorage.setItem(STATE_KEY, JSON.stringify({ state, returnTo: "/" }));

  const url = new URL(`${config().identityUrl}/connect/authorize`);
  url.searchParams.set("client_id", CLIENT_ID);
  url.searchParams.set("response_type", "code");
  url.searchParams.set("redirect_uri", REDIRECT_URI);
  url.searchParams.set("scope", SCOPE);
  url.searchParams.set("state", state);
  url.searchParams.set("code_challenge", await challengeFor(verifier));
  url.searchParams.set("code_challenge_method", "S256");

  window.location.assign(url);
}

let completion: Promise<boolean> | null = null;

/** Completes the sign-in once per page load; safe under React StrictMode. */
export function completeSignIn(): Promise<boolean> {
  completion ??= exchangeCode().catch((error: unknown) => {
    completion = null;
    throw error;
  });

  return completion;
}

async function exchangeCode(): Promise<boolean> {
  const params = new URLSearchParams(window.location.search);
  const code = params.get("code");
  const state = params.get("state");
  const error = params.get("error");

  if (error) {
    throw new Error(params.get("error_description") ?? error);
  }

  if (!code) {
    return false;
  }

  const verifier = sessionStorage.getItem(VERIFIER_KEY);
  const stored = sessionStorage.getItem(STATE_KEY);
  const expectedState = stored ? (JSON.parse(stored) as { state: string }).state : null;

  if (!verifier || !expectedState || state !== expectedState) {
    throw new Error("The sign-in response did not match this session. Start again.");
  }

  const response = await fetch(`${config().identityUrl}/connect/token`, {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: new URLSearchParams({
      grant_type: "authorization_code",
      code,
      redirect_uri: REDIRECT_URI,
      client_id: CLIENT_ID,
      code_verifier: verifier
    })
  });

  if (!response.ok) {
    throw new Error(`Token request failed with ${response.status}`);
  }

  const payload = (await response.json()) as { access_token: string };
  sessionStorage.setItem(TOKEN_KEY, payload.access_token);
  sessionStorage.removeItem(VERIFIER_KEY);
  sessionStorage.removeItem(STATE_KEY);

  window.history.replaceState({}, "", "/");
  return true;
}

/** Returns the current access token, if any. */
export function getToken(): string | null {
  return sessionStorage.getItem(TOKEN_KEY);
}

/** Clears the session. */
export function signOut(): void {
  sessionStorage.removeItem(TOKEN_KEY);
}
