/** Client for the portal endpoints of the core API. */

import { config } from "./config";

// The address comes from /config.json at runtime.
const api = () => config().apiBaseUrl;

export type QuietHours = {
  start: string;
  end: string;
};

export type PortalPanel = {
  id: string;
  siteId: string;
  serialNumber: string;
  model: string;
  status: string;
  armedState: string;
  armedStateChangedAt: string | null;
  siteName: string;
  street: string;
  siteQuietHours: QuietHours | null;
};

function authHeaders(token: string): HeadersInit {
  return { Authorization: `Bearer ${token}` };
}

/** Lists the panels the signed-in customer owns. */
export async function listPanels(token: string): Promise<PortalPanel[]> {
  const response = await fetch(`${api()}/portal/panels`, { headers: authHeaders(token) });

  if (!response.ok) {
    throw new Error(`Loading the panels failed with ${response.status}`);
  }

  return (await response.json()) as PortalPanel[];
}

/** Arms or disarms one of the customer's panels. */
export async function setArmedState(token: string, panelId: string, armed: boolean): Promise<PortalPanel> {
  const action = armed ? "arm" : "disarm";

  const response = await fetch(`${api()}/portal/panels/${panelId}/${action}`, {
    method: "POST",
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Changing the arming state failed with ${response.status}`);
  }

  return (await response.json()) as PortalPanel;
}

export type PortalIncident = {
  id: string;
  siteId: string;
  severity: string;
  status: string;
  title: string;
  openedAt: string;
  closedAt: string | null;
};

/** Lists the incident history of the customer's sites, newest first. */
export async function listIncidents(token: string): Promise<PortalIncident[]> {
  const response = await fetch(`${api()}/portal/incidents`, { headers: authHeaders(token) });

  if (!response.ok) {
    throw new Error(`Loading the incident history failed with ${response.status}`);
  }

  return (await response.json()) as PortalIncident[];
}

export type PortalTimelineEntry = {
  at: string;
  kind: string;
  description: string;
};

/** Loads the timeline of one of the customer's incidents. */
export async function getTimeline(token: string, incidentId: string): Promise<PortalTimelineEntry[]> {
  const response = await fetch(`${api()}/portal/incidents/${incidentId}/timeline`, {
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Loading the incident timeline failed with ${response.status}`);
  }

  return (await response.json()) as PortalTimelineEntry[];
}

export type PortalContact = {
  id: string;
  name: string;
  email: string;
};

/** Lists the people who receive alerts for one of the customer's sites. */
export async function listContacts(token: string, siteId: string): Promise<PortalContact[]> {
  const response = await fetch(`${api()}/portal/sites/${siteId}/contacts`, { headers: authHeaders(token) });

  if (!response.ok) {
    throw new Error(`Loading the alert contacts failed with ${response.status}`);
  }

  return (await response.json()) as PortalContact[];
}

/** Adds a contact to a site; the API refuses duplicates. */
export async function addContact(
  token: string,
  siteId: string,
  name: string,
  email: string
): Promise<PortalContact> {
  const response = await fetch(`${api()}/portal/sites/${siteId}/contacts`, {
    method: "POST",
    headers: { ...authHeaders(token), "Content-Type": "application/json" },
    body: JSON.stringify({ name, email })
  });

  if (!response.ok) {
    throw new Error(
      response.status === 409
        ? "That address already receives alerts for this site."
        : `Adding the contact failed with ${response.status}`
    );
  }

  return (await response.json()) as PortalContact;
}

/** Removes a contact from a site. */
export async function removeContact(token: string, siteId: string, contactId: string): Promise<void> {
  const response = await fetch(`${api()}/portal/sites/${siteId}/contacts/${contactId}`, {
    method: "DELETE",
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Removing the contact failed with ${response.status}`);
  }
}

/** Renames a site the customer owns. */
export async function renameSite(token: string, siteId: string, name: string): Promise<void> {
  const response = await fetch(`${api()}/portal/sites/${siteId}`, {
    method: "PUT",
    headers: { ...authHeaders(token), "Content-Type": "application/json" },
    body: JSON.stringify({ name })
  });

  if (!response.ok) {
    throw new Error(
      response.status === 400 ? "A site name must be between 1 and 200 characters." : `Renaming failed with ${response.status}`
    );
  }
}

/** Sets the window during which only alarms may reach the customer. */
export async function setQuietHours(
  token: string,
  siteId: string,
  start: string,
  end: string
): Promise<QuietHours> {
  const response = await fetch(`${api()}/portal/sites/${siteId}/quiet-hours`, {
    method: "PUT",
    headers: { ...authHeaders(token), "Content-Type": "application/json" },
    body: JSON.stringify({ start, end })
  });

  if (!response.ok) {
    throw new Error(
      response.status === 400
        ? "Start and end must be different times such as 23:00 and 07:00."
        : `Saving quiet hours failed with ${response.status}`
    );
  }

  return (await response.json()) as QuietHours;
}

/** Removes the window, returning the site to round-the-clock notification. */
export async function clearQuietHours(token: string, siteId: string): Promise<void> {
  const response = await fetch(`${api()}/portal/sites/${siteId}/quiet-hours`, {
    method: "DELETE",
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Removing quiet hours failed with ${response.status}`);
  }
}
