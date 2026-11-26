import { useCallback, useEffect, useState } from "react";
import { acknowledgeIncident, listIncidents, type Incident } from "./api";
import { getToken, login, logout } from "./auth";

/**
 * Operations console: one screen with the incident queue.
 *
 * The token lives in session storage, so a refresh keeps the operator signed in inside the tab and
 * closing the tab ends the session.
 */
export function App() {
  const [token, setToken] = useState<string | null>(getToken());
  const [incidents, setIncidents] = useState<Incident[]>([]);
  const [statusFilter, setStatusFilter] = useState<string>("Open");
  const [email, setEmail] = useState("operator@alarmhub.local");
  const [password, setPassword] = useState("dev");
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async (accessToken: string) => {
    setLoading(true);
    setError(null);

    try {
      setIncidents(await listIncidents(accessToken, statusFilter));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Unknown error");
    } finally {
      setLoading(false);
    }
  }, [statusFilter]);

  useEffect(() => {
    if (token) {
      void load(token);
    }
  }, [token, load]);

  async function handleSignIn(event: React.FormEvent) {
    event.preventDefault();
    setError(null);

    try {
      await login(email, password);
      setToken(getToken());
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Sign-in failed");
    }
  }

  async function handleAcknowledge(id: string) {
    if (!token) {
      return;
    }

    setBusyId(id);
    setError(null);

    try {
      await acknowledgeIncident(token, id);
      await load(token);
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Acknowledge failed");
    } finally {
      setBusyId(null);
    }
  }

  if (!token) {
    return (
      <main className="signin">
        <h1>AlarmHub operations</h1>
        <p className="muted">Sign in with the identity service to open the incident queue.</p>

        <form onSubmit={handleSignIn}>
          <label>
            Operator e-mail
            <input
              type="email"
              value={email}
              onChange={(event) => setEmail(event.target.value)}
              required
            />
          </label>
          <label>
            Password
            <input
              type="password"
              value={password}
              onChange={(event) => setPassword(event.target.value)}
              required
            />
          </label>
          <button type="submit">Sign in</button>
        </form>

        {error && <p className="error">{error}</p>}
        <p className="muted">Development credentials: any e-mail, password “dev”.</p>
      </main>
    );
  }

  return (
    <main className="console">
      <header>
        <div>
          <h1>Incident queue</h1>
          <p className="muted">
            {incidents.length} incidents · filtered by {statusFilter.toLowerCase() || "all"}
          </p>
        </div>
        <div className="actions">
          <select value={statusFilter} onChange={(event) => setStatusFilter(event.target.value)}>
            <option value="Open">Open</option>
            <option value="Acknowledged">Acknowledged</option>
            <option value="Closed">Closed</option>
            <option value="">All</option>
          </select>
          <button
            className="ghost"
            onClick={() => {
              logout();
              setToken(null);
              setIncidents([]);
            }}
          >
            Sign out
          </button>
        </div>
      </header>

      {error && <p className="error">{error}</p>}
      {loading && <p className="muted">Loading…</p>}

      <ul className="incidents">
        {incidents.map((incident) => (
          <li key={incident.id} className={`incident severity-${incident.severity.toLowerCase()}`}>
            <div className="incident-main">
              <span className="badge">{incident.severity}</span>
              <strong>{incident.title}</strong>
              <span className="muted">site {incident.siteId.slice(0, 8)}</span>
            </div>
            <div className="incident-meta">
              <span>{new Date(incident.openedAt).toLocaleString()}</span>
              <span className="status">{incident.status}</span>
              {incident.status === "Open" && (
                <button
                  disabled={busyId === incident.id}
                  onClick={() => void handleAcknowledge(incident.id)}
                >
                  {busyId === incident.id ? "Acknowledging…" : "Acknowledge"}
                </button>
              )}
            </div>
          </li>
        ))}
      </ul>

      {!loading && incidents.length === 0 && <p className="muted">Nothing here. Good news.</p>}
    </main>
  );
}
