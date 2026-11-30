import { useEffect, useState } from "react";
import {
  addSensor,
  armPanel,
  disarmPanel,
  getPanelDetails,
  listCustomers,
  listPanels,
  listSites,
  SENSOR_TYPES,
  type Customer,
  type Panel,
  type PanelDetails,
  type Site
} from "./api";

/**
 * Directory and zone configuration: customer → site → panel → zones.
 *
 * The view answers the two questions support asks first ("who owns this panel" and "which zone
 * triggered") and lets an installer wire a new zone without opening a terminal.
 */
export function Customers({ token }: { token: string }) {
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [customer, setCustomer] = useState<Customer | null>(null);
  const [sites, setSites] = useState<Site[]>([]);
  const [site, setSite] = useState<Site | null>(null);
  const [panels, setPanels] = useState<Panel[]>([]);
  const [error, setError] = useState<string | null>(null);

  const [expandedPanel, setExpandedPanel] = useState<PanelDetails | null>(null);
  const [zoneNumber, setZoneNumber] = useState("1");
  const [zoneType, setZoneType] = useState<string>(SENSOR_TYPES[0]);
  const [zoneName, setZoneName] = useState("Front door");
  const [busy, setBusy] = useState(false);
  const [arming, setArming] = useState(false);

  useEffect(() => {
    listCustomers(token)
      .then(setCustomers)
      .catch((caught: unknown) => setError(caught instanceof Error ? caught.message : "Loading customers failed"));
  }, [token]);

  async function openCustomer(selected: Customer) {
    setCustomer(selected);
    setSite(null);
    setPanels([]);
    setExpandedPanel(null);
    setError(null);

    try {
      setSites(await listSites(token, selected.id));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Loading sites failed");
    }
  }

  async function openSite(selected: Site) {
    setSite(selected);
    setExpandedPanel(null);
    setError(null);

    try {
      setPanels(await listPanels(token, selected.id));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Loading panels failed");
    }
  }

  /** Loads the panel with its zones; selecting the same panel again collapses it. */
  async function togglePanel(panel: Panel) {
    if (expandedPanel?.id === panel.id) {
      setExpandedPanel(null);
      return;
    }

    setError(null);

    try {
      const details = await getPanelDetails(token, panel.id);
      setExpandedPanel(details);
      setZoneNumber(String(details.sensors.length + 1));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Loading the panel failed");
    }
  }

  /** Arms or disarms the open panel and refreshes the zones block. */
  async function handleArmedState(armed: boolean) {
    if (!expandedPanel) {
      return;
    }

    setArming(true);
    setError(null);

    try {
      const updated = armed
        ? await armPanel(token, expandedPanel.id)
        : await disarmPanel(token, expandedPanel.id);

      setPanels((current) =>
        current.map((candidate) =>
          candidate.id === updated.id ? { ...candidate, armedState: updated.armedState } : candidate
        )
      );

      setExpandedPanel(await getPanelDetails(token, expandedPanel.id));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Changing the arming state failed");
    } finally {
      setArming(false);
    }
  }

  async function submitZone(event: React.FormEvent) {
    event.preventDefault();

    if (!expandedPanel) {
      return;
    }

    setBusy(true);
    setError(null);

    try {
      await addSensor(token, expandedPanel.id, Number(zoneNumber), zoneType, zoneName);
      setExpandedPanel(await getPanelDetails(token, expandedPanel.id));
      setZoneName("");
      setZoneNumber(String(expandedPanel.sensors.length + 2));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Adding the zone failed");
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="directory">
      <h2>Customers</h2>
      {error && <p className="error">{error}</p>}

      <ul className="directory-list">
        {customers.map((item) => (
          <li key={item.id}>
            <button
              className={customer?.id === item.id ? "directory-item active" : "directory-item"}
              onClick={() => void openCustomer(item)}
            >
              <strong>{item.name}</strong>
              <span className="muted">{item.email}</span>
              {!item.isActive && <span className="badge">inactive</span>}
            </button>

            {customer?.id === item.id && (
              <ul className="directory-list nested">
                {sites.map((currentSite) => (
                  <li key={currentSite.id}>
                    <button
                      className={site?.id === currentSite.id ? "directory-item active" : "directory-item"}
                      onClick={() => void openSite(currentSite)}
                    >
                      <strong>{currentSite.name}</strong>
                      <span className="muted">{currentSite.address}</span>
                    </button>

                    {site?.id === currentSite.id && (
                      <ul className="directory-list nested">
                        {panels.map((panel) => (
                          <li key={panel.id}>
                            <button className="directory-panel" onClick={() => void togglePanel(panel)}>
                              <strong>{panel.serialNumber}</strong>
                              <span className="muted">{panel.model}</span>
                              <span
                                className={`badge armed-${
                                  (expandedPanel?.id === panel.id ? expandedPanel.armedState : panel.armedState).toLowerCase()
                                }`}
                              >
                                {expandedPanel?.id === panel.id ? expandedPanel.armedState : panel.armedState}
                              </span>
                              {expandedPanel?.id === panel.id && (
                                <span className="muted">
                                  {expandedPanel.sensors.length} zone
                                  {expandedPanel.sensors.length === 1 ? "" : "s"}
                                </span>
                              )}
                              <span className={`badge status-${panel.status.toLowerCase()}`}>{panel.status}</span>
                            </button>

                            {expandedPanel?.id === panel.id && (
                              <div className="zones">
                                <ul className="zone-list">
                                  {expandedPanel.sensors.map((sensor) => (
                                    <li key={sensor.id}>
                                      <span className="badge">zone {sensor.zoneNumber}</span>
                                      <strong>{sensor.type}</strong>
                                      <span className="muted">{sensor.name}</span>
                                    </li>
                                  ))}
                                  {expandedPanel.sensors.length === 0 && (
                                    <li className="muted">No zones wired yet.</li>
                                  )}
                                </ul>

                                <div className="arming">
                                  <span className="muted">Arming state</span>
                                  <button
                                    className="secondary small"
                                    disabled={arming || expandedPanel.armedState === "Armed"}
                                    onClick={() => void handleArmedState(true)}
                                  >
                                    Arm
                                  </button>
                                  <button
                                    className="secondary small"
                                    disabled={arming || expandedPanel.armedState === "Disarmed"}
                                    onClick={() => void handleArmedState(false)}
                                  >
                                    Disarm
                                  </button>
                                </div>

                                <form className="zone-form" onSubmit={submitZone}>
                                  <label>
                                    Zone
                                    <input
                                      type="number"
                                      min={1}
                                      value={zoneNumber}
                                      onChange={(event) => setZoneNumber(event.target.value)}
                                      required
                                    />
                                  </label>
                                  <label>
                                    Type
                                    <select value={zoneType} onChange={(event) => setZoneType(event.target.value)}>
                                      {SENSOR_TYPES.map((type) => (
                                        <option key={type} value={type}>
                                          {type}
                                        </option>
                                      ))}
                                    </select>
                                  </label>
                                  <label>
                                    Name
                                    <input
                                      value={zoneName}
                                      onChange={(event) => setZoneName(event.target.value)}
                                      placeholder="Front door"
                                      required
                                    />
                                  </label>
                                  <button type="submit" disabled={busy || zoneName.trim().length === 0}>
                                    {busy ? "Adding…" : "Add zone"}
                                  </button>
                                </form>
                              </div>
                            )}
                          </li>
                        ))}
                        {panels.length === 0 && <li className="muted">No panels at this site yet.</li>}
                      </ul>
                    )}
                  </li>
                ))}
                {sites.length === 0 && <li className="muted">No sites for this customer yet.</li>}
              </ul>
            )}
          </li>
        ))}
      </ul>

      {customers.length === 0 && !error && <p className="muted">No customers yet — register a panel to create one.</p>}
    </section>
  );
}
