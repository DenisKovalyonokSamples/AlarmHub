/**
 * Development login for the operations console.
 *
 * The console is a public client of the identity service. Locally it uses the password grant so an
 * operator can sign in without a hosted login page; in production the same client is switched to
 * Auth0 / authorization-code + PKCE, and only the two constants below change.
 */

const IDENTITY = "http://localhost:5082";
const CLIENT_ID = "alarmhub-console-spa";
const SCOPE = "alarms.read alarms.write";

const TOKEN_KEY = "alarmhub.access_token";

/** Requests an access token for the supplied operator credentials. */
export async function login(email: string, password: string): Promise<void> {
  const body = new URLSearchParams({
    grant_type: "password",
    client_id: CLIENT_ID,
    username: email,
    password,
    scope: SCOPE
  });

  const response = await fetch(`${IDENTITY}/connect/token`, {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body
  });

  if (!response.ok) {
    throw new Error(`Sign-in failed with ${response.status}`);
  }

  const payload = (await response.json()) as { access_token: string };
  sessionStorage.setItem(TOKEN_KEY, payload.access_token);
}

/** Returns the current access token, if any. */
export function getToken(): string | null {
  return sessionStorage.getItem(TOKEN_KEY);
}

/** Clears the session. */
export function logout(): void {
  sessionStorage.removeItem(TOKEN_KEY);
}
