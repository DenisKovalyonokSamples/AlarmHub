import { useEffect, useState } from "react";
import { listCustomers, listPanels, listSites, type Customer, type Panel, type Site } from "./api";

/**
 * Read-only drill-down: customer → sites → panels.
 *
 * The view answers the question the operations team asks first ("where is this panel installed and
 * who owns it") without a second application.
 */
export function Customers({ token }: { token: string }) {
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [customer, setCustomer] = useState<Customer | null>(null);
  const [sites, setSites] = useState<Site[]>([]);
  const [site, setSite] = useState<Site | null>(null);
  const [panels, setPanels] = useState<Panel[]>([]);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    listCustomers(token)
      .then(setCustomers)
      .catch((caught: unknown) => setError(caught instanceof Error ? caught.message : "Loading customers failed"));
  }, [token]);

  async function openCustomer(selected: Customer) {
    setCustomer(selected);
    setSite(null);
    setPanels([]);
    setError(null);

    try {
      setSites(await listSites(token, selected.id));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Loading sites failed");
    }
  }

  async function openSite(selected: Site) {
    setSite(selected);
    setError(null);

    try {
      setPanels(await listPanels(token, selected.id));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Loading panels failed");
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
                          <li key={panel.id} className="directory-panel">
                            <strong>{panel.serialNumber}</strong>
                            <span className="muted">{panel.model}</span>
                            <span className="badge">{panel.status}</span>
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
