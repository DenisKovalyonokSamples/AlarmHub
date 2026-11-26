/** Typed client for the processing service incident API. */

const API = "http://localhost:5083";

export type Incident = {
  id: string;
  siteId: string;
  panelId: string;
  triggerEventId: string;
  severity: string;
  status: string;
  title: string;
  openedAt: string;
};

function authHeaders(token: string): HeadersInit {
  return { Authorization: `Bearer ${token}` };
}

/** Loads incidents, newest first, optionally filtered by status. */
export async function listIncidents(token: string, status?: string): Promise<Incident[]> {
  const url = new URL(`${API}/api/incidents`);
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
  const response = await fetch(`${API}/api/incidents/${id}/acknowledge`, {
    method: "POST",
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Acknowledge failed with ${response.status}`);
  }

  return (await response.json()) as Incident;
}

export type TimelineEntry = {
  at: string;
  kind: string;
  description: string;
};

/** Loads the timeline of one incident (device event, opening, acknowledgement). */
export async function getTimeline(token: string, id: string): Promise<TimelineEntry[]> {
  const response = await fetch(`${API}/api/incidents/${id}/timeline`, {
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Loading the timeline failed with ${response.status}`);
  }

  return (await response.json()) as TimelineEntry[];
}
