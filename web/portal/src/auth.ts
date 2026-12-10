/**
 * Sign-in for the customer portal.
 *
 * The flow lives in `web/shared/auth.ts`; the portal keeps its own client id and scopes so a customer
 * token can never reach the operations endpoints.
 */

import { createAuthFlow } from "../../shared/auth";
import { config } from "./config";

const flow = createAuthFlow({
  clientId: "alarmhub-portal-spa",
  scope: "portal.read portal.write offline_access",
  identityUrl: () => config().identityUrl,
  storagePrefix: "alarmhub.portal"
});

/** Sends the browser to the identity host, which renders the sign-in form. */
export const startSignIn = flow.startSignIn;

/** Resolves to true when this page load completed a callback. */
export async function completeSignIn(): Promise<boolean> {
  const returnTo = await flow.completeSignIn();
  return returnTo !== null;
}

/** Returns the current access token, if any. */
export const getToken = flow.getToken;

/** Clears the session. */
export const signOut = flow.logout;
