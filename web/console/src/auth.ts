/**
 * Sign-in for the operations console.
 *
 * The flow itself lives in `web/shared/auth.ts`: the console only decides who it is (client id,
 * scopes, storage namespace) and resolves the identity host from the runtime configuration.
 */

import { createAuthFlow } from "../../shared/auth";
import { config } from "./config";

const flow = createAuthFlow({
  clientId: "alarmhub-console-spa",
  scope: "openid alarms.read alarms.write offline_access",
  identityUrl: () => config().identityUrl,
  storagePrefix: "alarmhub"
});

/** Sends the browser to the identity host. */
export const startSignIn = flow.startSignIn;

/** Completes the callback; resolves to the path to return to, or null when there was no callback. */
export const completeSignIn = flow.completeSignIn;

/** Returns the current access token, if any. */
export const getToken = flow.getToken;

/** Clears the session. */
export const logout = flow.logout;
