/** Client for the portal endpoints of the core API. */

const API = import.meta.env.VITE_API_URL ?? "http://localhost:5080";

export type PortalPanel = {
  id: string;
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
  const response = await fetch(`${API}/portal/panels`, { headers: authHeaders(token) });

  if (!response.ok) {
    throw new Error(`Loading the panels failed with ${response.status}`);
  }

  return (await response.json()) as PortalPanel[];
}

/** Arms or disarms one of the customer's panels. */
export async function setArmedState(token: string, panelId: string, armed: boolean): Promise<PortalPanel> {
  const action = armed ? "arm" : "disarm";

  const response = await fetch(`${API}/portal/panels/${panelId}/${action}`, {
    method: "POST",
    headers: authHeaders(token)
  });

  if (!response.ok) {
    throw new Error(`Changing the arming state failed with ${response.status}`);
  }

  return (await response.json()) as PortalPanel;
}
