/** Typed clients for the two services the console talks to. */

import { config } from "./config";

// Addresses come from /config.json at runtime; the module keeps no hardcoded host.
const processingUrl = () => config().processingBaseUrl;
const coreUrl = () => config().apiBaseUrl;
const notificationsUrl = () => config().notificationsBaseUrl;

export type Incident = {
  id: string;
  siteId: string;
  panelId: string;
  triggerEventId: string;
  severity: string;
  status: string;
  title: string;
  openedAt: string;
  acknowledgedAt: string | null;
};

export type TimelineEntry = {
  at: string;
  kind: string;
  description: string;
};

export type Panel = {
  id: string;
  siteId: string;
  serialNumber: string;
  model: string;
  status: string;
  armedState: string;
};

function authHeaders(token: string): HeadersInit {
  return { Authorization: `Bearer ${token}` };
}

/** Loads incidents, newest first, optionally filtered by status. */
export async function listIncidents(token: string, status?: string): Promise<Incident[]> {
  const url = new URL(`${processingUrl()}/api/incidents`);
  url.searchParams.set("take", "50");

  if (status) {
    url.searchParams.set("status", status);
  }

  const response = await fetch(url, { headers: authHeaders(token) });

  if (!response.ok) {
    throw new Error(`Listing incidents failed with ${response.status}`);
  }

  return (await response.json()) as Incident[];
}

/** Acknowledges one incident; the API answers 409 when it was already acknowledged. */
export async function acknowledgeIncident(token: string, id: string): Promise<Incident> {
  const response = await fetch(`${processingUrl()}/api/incidents/${id}/acknowledge`, {
    method: "POST",
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Acknowledge failed with ${response.status}`);
  }

  return (await response.json()) as Incident;
}

/** Closes a resolved incident; only acknowledged incidents can be closed. */
export async function closeIncident(token: string, id: string): Promise<Incident> {
  const response = await fetch(`${processingUrl()}/api/incidents/${id}/close`, {
    method: "POST",
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Closing the incident failed with ${response.status}`);
  }

  return (await response.json()) as Incident;
}

/** Loads the timeline of one incident (device event, opening, acknowledgement). */
export async function getTimeline(token: string, id: string): Promise<TimelineEntry[]> {
  const response = await fetch(`${processingUrl()}/api/incidents/${id}/timeline`, {
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Loading the timeline failed with ${response.status}`);
  }

  return (await response.json()) as TimelineEntry[];
}

/** Lists panels so the operator can simulate telemetry for one of them. */
export async function listPanels(token: string, siteId?: string): Promise<Panel[]> {
  const url = new URL(`${coreUrl()}/api/panels`);
  url.searchParams.set("take", "50");

  if (siteId) {
    url.searchParams.set("siteId", siteId);
  }

  const response = await fetch(url, { headers: authHeaders(token) });

  if (!response.ok) {
    throw new Error(`Listing panels failed with ${response.status}`);
  }

  return (await response.json()) as Panel[];
}

/** Lists customers, newest first. */
export async function listCustomers(token: string): Promise<Customer[]> {
  const response = await fetch(`${coreUrl()}/api/customers?take=50`, { headers: authHeaders(token) });

  if (!response.ok) {
    throw new Error(`Listing customers failed with ${response.status}`);
  }

  return (await response.json()) as Customer[];
}

/** Lists sites, optionally limited to one customer. */
export async function listSites(token: string, customerId?: string): Promise<Site[]> {
  const url = new URL(`${coreUrl()}/api/sites`);
  url.searchParams.set("take", "50");

  if (customerId) {
    url.searchParams.set("customerId", customerId);
  }

  const response = await fetch(url, { headers: authHeaders(token) });

  if (!response.ok) {
    throw new Error(`Listing sites failed with ${response.status}`);
  }

  return (await response.json()) as Site[];
}

/** Asks the API to fabricate one alarm for the panel; ingest queues it like real hardware. */
export async function simulateAlarm(token: string, panelId: string): Promise<{ eventId: string; status: string }> {
  const response = await fetch(`${coreUrl()}/api/panels/${panelId}/simulate-alarm`, {
    method: "POST",
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Simulating an alarm failed with ${response.status}`);
  }

  return (await response.json()) as { eventId: string; status: string };
}

export type Customer = {
  id: string;
  name: string;
  email: string;
  isActive: boolean;
};

export type Site = {
  id: string;
  customerId: string;
  name: string;
  address: string;
};

export type RegisteredPanel = {
  id: string;
  siteId: string;
  serialNumber: string;
  model: string;
  apiKey: string;
};

/** Creates a customer (the account that owns sites and panels). */
export async function createCustomer(token: string, name: string, email: string): Promise<Customer> {
  const response = await fetch(`${coreUrl()}/api/customers`, {
    method: "POST",
    headers: { ...authHeaders(token), "Content-Type": "application/json" },
    body: JSON.stringify({ name, email })
  });

  if (!response.ok) {
    throw new Error(`Creating the customer failed with ${response.status}`);
  }

  return (await response.json()) as Customer;
}

/** Creates a site for a customer. */
export async function createSite(
  token: string,
  site: {
    customerId: string;
    name: string;
    street: string;
    city: string;
    postalCode: string;
    countryCode: string;
    timeZoneId: string;
  }
): Promise<Site> {
  const response = await fetch(`${coreUrl()}/api/sites`, {
    method: "POST",
    headers: { ...authHeaders(token), "Content-Type": "application/json" },
    body: JSON.stringify(site)
  });

  if (!response.ok) {
    throw new Error(`Creating the site failed with ${response.status}`);
  }

  return (await response.json()) as Site;
}

/** Registers a panel and returns the plaintext API key exactly once. */
export async function createPanel(
  token: string,
  siteId: string,
  serialNumber: string,
  model: string
): Promise<RegisteredPanel> {
  const response = await fetch(`${coreUrl()}/api/panels`, {
    method: "POST",
    headers: { ...authHeaders(token), "Content-Type": "application/json" },
    body: JSON.stringify({ siteId, serialNumber, model })
  });

  if (!response.ok) {
    throw new Error(`Registering the panel failed with ${response.status}`);
  }

  return (await response.json()) as RegisteredPanel;
}


export type Notification = {
  id: string;
  incidentId: string;
  siteId: string;
  channel: string;
  recipient: string;
  subject: string;
  status: string;
  attempts: number;
  sentAt: string | null;
  lastError: string | null;
};

/** Loads the delivery history, newest first. */
export async function listNotifications(token: string, status?: string): Promise<Notification[]> {
  const url = new URL(`${notificationsUrl()}/api/notifications`);
  url.searchParams.set("take", "50");

  if (status) {
    url.searchParams.set("status", status);
  }

  const response = await fetch(url, { headers: authHeaders(token) });

  if (!response.ok) {
    throw new Error(`Listing notifications failed with ${response.status}`);
  }

  return (await response.json()) as Notification[];
}

/** Redelivers a failed notification; the API answers 409 when it was already sent. */
export async function retryNotification(token: string, id: string): Promise<Notification> {
  const response = await fetch(`${notificationsUrl()}/api/notifications/${id}/retry`, {
    method: "POST",
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Retrying the notification failed with ${response.status}`);
  }

  return (await response.json()) as Notification;
}

export type SeverityCount = {
  severity: string;
  count: number;
};

export type IncidentMetrics = {
  total: number;
  open: number;
  acknowledged: number;
  closed: number;
  breachedOpen: number;
  averageAcknowledgeMinutes: number | null;
  averageCloseMinutes: number | null;
  oldestOpenMinutes: number | null;
  bySeverity: SeverityCount[];
};

/** Service levels for the operations overview. */
export async function getIncidentMetrics(token: string): Promise<IncidentMetrics> {
  const response = await fetch(`${processingUrl()}/api/incidents/metrics`, {
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Loading the metrics failed with ${response.status}`);
  }

  return (await response.json()) as IncidentMetrics;
}

export type Sensor = {
  id: string;
  panelId: string;
  zoneNumber: number;
  type: string;
  name: string;
  isActive: boolean;
};

export type PanelDetails = {
  id: string;
  siteId: string;
  serialNumber: string;
  model: string;
  status: string;
  armedState: string;
  armedStateChangedAt: string | null;
  lastSeenAt: string | null;
  sensors: Sensor[];
};

/** Sensor kinds the API accepts; mirrors AlarmHub.Api.Domain.Sensors.SensorType. */
export const SENSOR_TYPES = ["Contact", "Motion", "GlassBreak", "Smoke", "WaterLeak", "Panic"] as const;

/** Loads one panel with the zones wired to it. */
export async function getPanelDetails(token: string, panelId: string): Promise<PanelDetails> {
  const response = await fetch(`${coreUrl()}/api/panels/${panelId}`, { headers: authHeaders(token) });

  if (!response.ok) {
    throw new Error(`Loading the panel failed with ${response.status}`);
  }

  return (await response.json()) as PanelDetails;
}

/** Adds a zone to a panel; the API rejects a zone number that is already used. */
export async function addSensor(
  token: string,
  panelId: string,
  zoneNumber: number,
  type: string,
  name: string
): Promise<Sensor> {
  const response = await fetch(`${coreUrl()}/api/panels/${panelId}/sensors`, {
    method: "POST",
    headers: { ...authHeaders(token), "Content-Type": "application/json" },
    body: JSON.stringify({ zoneNumber, type, name })
  });

  if (!response.ok) {
    throw new Error(`Adding the zone failed with ${response.status}`);
  }

  return (await response.json()) as Sensor;
}

/** Arms the panel: zone activity becomes an alarm again. */
export async function armPanel(token: string, panelId: string): Promise<Panel> {
  return setArmedState(token, panelId, "arm");
}

/** Disarms the panel: zone activity is stored but does not page the monitoring centre. */
export async function disarmPanel(token: string, panelId: string): Promise<Panel> {
  return setArmedState(token, panelId, "disarm");
}

async function setArmedState(token: string, panelId: string, action: "arm" | "disarm"): Promise<Panel> {
  const response = await fetch(`${coreUrl()}/api/panels/${panelId}/${action}`, {
    method: "POST",
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Changing the arming state failed with ${response.status}`);
  }

  return (await response.json()) as Panel;
}
