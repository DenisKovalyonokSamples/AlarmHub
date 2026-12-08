import { useCallback, useEffect, useState } from "react";
import { listIncidents, listPanels, setArmedState, type PortalIncident, type PortalPanel } from "./api";
import { completeSignIn, getToken, signOut, startSignIn } from "./auth";

/**
 * Customer portal: the site owner sees their panels and arms or disarms them.
 *
 * Deliberately small: one screen, two actions, no incident data. Everything here is scoped by the
 * portal token, and the API filters by the customer behind the signed-in e-mail.
 */
export function App() {
  const [token, setToken] = useState<string | null>(getToken());
  const [panels, setPanels] = useState<PortalPanel[]>([]);
  const [incidents, setIncidents] = useState<PortalIncident[]>([]);
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async (accessToken: string) => {
    setLoading(true);
    setError(null);

    try {
      setPanels(await listPanels(accessToken));

      // The history is secondary: a failure there must not hide the arm/disarm controls.
      try {
        setIncidents(await listIncidents(accessToken));
      } catch {
        setIncidents([]);
      }
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Loading the panels failed");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    let cancelled = false;

    void (async () => {
      try {
        const completed = await completeSignIn();

        if (!cancelled && completed) {
          setToken(getToken());
        }
      } catch (caught) {
        if (!cancelled) {
          setError(caught instanceof Error ? caught.message : "Sign-in failed");
        }
      }
    })();

    return () => {
      cancelled = true;
    };
  }, []);

  useEffect(() => {
    if (token) {
      void load(token);
    }
  }, [token, load]);

  async function toggle(panel: PortalPanel) {
    if (!token) {
      return;
    }

    setBusyId(panel.id);
    setError(null);

    try {
      const updated = await setArmedState(token, panel.id, panel.armedState !== "Armed");
      setPanels((current) => current.map((item) => (item.id === updated.id ? updated : item)));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Changing the arming state failed");
    } finally {
      setBusyId(null);
    }
  }

  if (!token) {
    return (
      <main className="signin">
        <h1>AlarmHub</h1>
        <p className="muted">Sign in to see your alarm system and arm or disarm it.</p>
        <button onClick={() => void startSignIn()}>Sign in</button>
        {error && <p className="error">{error}</p>}
        <p className="muted">You will be taken to the AlarmHub identity service; the password stays there.</p>
      </main>
    );
  }

  return (
    <main className="portal">
      <header>
        <div>
          <h1>Your alarm system</h1>
          <p className="muted">{panels.length} panel{panels.length === 1 ? "" : "s"} registered to your account</p>
        </div>
        <button
          className="ghost"
          onClick={() => {
            signOut();
            setToken(null);
            setPanels([]);
          }}
        >
          Sign out
        </button>
      </header>

      {error && <p className="error">{error}</p>}
      {loading && <p className="muted">Loading…</p>}

      <ul className="panels">
        {panels.map((panel) => (
          <li key={panel.id} className={`panel armed-${panel.armedState.toLowerCase()}`}>
            <div className="panel-main">
              <strong>{panel.siteName}</strong>
              <span className="muted">{panel.street}</span>
            </div>
            <div className="panel-meta">
              <span className="badge">{panel.serialNumber}</span>
              <span className={`badge status-${panel.status.toLowerCase()}`}>{panel.status}</span>
              <span className={`badge armed-${panel.armedState.toLowerCase()}`}>{panel.armedState}</span>
              <button disabled={busyId === panel.id} onClick={() => void toggle(panel)}>
                {busyId === panel.id ? "Working…" : panel.armedState === "Armed" ? "Disarm" : "Arm"}
              </button>
            </div>
          </li>
        ))}
      </ul>

      {!loading && panels.length === 0 && !error && (
        <p className="muted">No panels are linked to your account yet. Contact your installer.</p>
      )}

      <section className="history">
        <h2>Recent alarms</h2>

        <ul className="incidents">
          {incidents.map((incident) => (
            <li key={incident.id} className={`incident severity-${incident.severity.toLowerCase()}`}>
              <span className="badge">{incident.severity}</span>
              <strong>{incident.title}</strong>
              <span className="muted">{new Date(incident.openedAt).toLocaleString()}</span>
              <span className="badge">{incident.status}</span>
            </li>
          ))}
        </ul>

        {incidents.length === 0 && <p className="muted">No alarms so far. That is the good kind of quiet.</p>}
      </section>
    </main>
  );
}
