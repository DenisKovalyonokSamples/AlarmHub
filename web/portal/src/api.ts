/** Client for the portal endpoints of the core API. */

import { config } from "./config";

// The address comes from /config.json at runtime.
const api = () => config().apiBaseUrl;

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
