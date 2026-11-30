import { useCallback, useEffect, useRef, useState } from "react";
import {
  acknowledgeIncident,
  closeIncident,
  getTimeline,
  listIncidents,
  listPanels,
  simulateAlarm,
  type Incident,
  type Panel,
  type TimelineEntry
} from "./api";
import { completeSignIn, getToken, logout, startSignIn } from "./auth";
import { Customers } from "./Customers";
import { Notifications } from "./Notifications";
import { Overview } from "./Overview";
import { Onboarding } from "./Onboarding";

type View = "incidents" | "overview" | "customers" | "notifications";

/**
 * Operations console: incident queue with timeline, panel simulation, and a customer/site/panel
 * directory. The token lives in session storage, so a refresh keeps the operator signed in inside
 * the tab and closing the tab ends the session.
 */
export function App() {
  const [token, setToken] = useState<string | null>(getToken());
  const [view, setView] = useState<View>("incidents");

  const [incidents, setIncidents] = useState<Incident[]>([]);
  const [statusFilter, setStatusFilter] = useState<string>("Open");
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [timeline, setTimeline] = useState<TimelineEntry[]>([]);

  const [panels, setPanels] = useState<Panel[]>([]);
  const [panelId, setPanelId] = useState<string>("");
  const [simulating, setSimulating] = useState(false);
  const [onboarding, setOnboarding] = useState(false);

  // Responses can arrive out of order when the operator changes the filter while a request is in
  // flight; only the newest request is allowed to update the list.
  const loadSequence = useRef(0);

  const load = useCallback(async (accessToken: string) => {
    const sequence = ++loadSequence.current;
    setLoading(true);
    setError(null);

    try {
      const loaded = await listIncidents(accessToken, statusFilter);

      if (sequence === loadSequence.current) {
        setIncidents(loaded);
      }
    } catch (caught) {
      if (sequence === loadSequence.current) {
        setError(caught instanceof Error ? caught.message : "Unknown error");
      }
    } finally {
      if (sequence === loadSequence.current) {
        setLoading(false);
      }
    }
  }, [statusFilter]);

  const reloadPanels = useCallback(async (accessToken: string) => {
    try {
      const loaded = await listPanels(accessToken);
      setPanels(loaded);
      setPanelId((current) => current || loaded[0]?.id || "");
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Loading panels failed");
    }
  }, []);

  useEffect(() => {
    if (token) {
      void load(token);
      void reloadPanels(token);
    }
  }, [token, load, reloadPanels]);

  // The queue polls itself so incidents raised by a panel show up without a manual refresh;
  // this also keeps the end-to-end smoke independent of exact pipeline latency. Polling pauses while
  // an incident is expanded so the list does not re-render under the operator reading the timeline.
  useEffect(() => {
    if (!token || selectedId) {
      return;
    }

    const timer = setInterval(() => void load(token), 5000);
    return () => clearInterval(timer);
  }, [token, load, selectedId]);

  async function handleSignIn(event: React.FormEvent) {
    event.preventDefault();
    setError(null);

    try {
      // The identity host renders the form, so the password never passes through this application.
      await startSignIn();
      setToken(getToken());
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Sign-in failed");
    }
  }

  // Coming back from the identity host: exchange the code, then drop it from the address bar.
  useEffect(() => {
    let cancelled = false;

    void (async () => {
      try {
        const returnTo = await completeSignIn();

        if (!cancelled && returnTo !== null) {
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

  /**
   * Opens the timeline of an incident.
   *
   * Selecting a row is idempotent: clicking the same incident again re-fetches instead of closing.
   * Closing is an explicit action (the collapse button) so an operator never loses the timeline by
   * clicking the row twice, and the queue refreshes cannot flip the panel shut.
   */
  async function openTimeline(id: string) {
    if (!token) {
      return;
    }

    setSelectedId(id);
    setError(null);

    try {
      setTimeline(await getTimeline(token, id));
    } catch (caught) {
      setTimeline([]);
      setError(caught instanceof Error ? caught.message : "Loading the timeline failed");
    }
  }

  /** Collapses the timeline panel. */
  function collapseTimeline() {
    setSelectedId(null);
    setTimeline([]);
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

      if (selectedId === id) {
        setTimeline(await getTimeline(token, id));
      }
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Acknowledge failed");
    } finally {
      setBusyId(null);
    }
  }

  async function handleClose(id: string) {
    if (!token) {
      return;
    }

    setBusyId(id);
    setError(null);

    try {
      await closeIncident(token, id);
      await load(token);

      if (selectedId === id) {
        setTimeline(await getTimeline(token, id));
      }
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Closing the incident failed");
    } finally {
      setBusyId(null);
    }
  }

  async function handleSimulate() {
    if (!token || !panelId) {
      return;
    }

    setSimulating(true);
    setError(null);

    try {
      await simulateAlarm(token, panelId);

      // The event travels through the broker, so give the pipeline a moment before reloading.
      await new Promise((resolve) => setTimeout(resolve, 2500));
      await load(token);
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Simulating an alarm failed");
    } finally {
      setSimulating(false);
    }
  }

  if (!token) {
    return (
      <main className="signin">
        <h1>AlarmHub operations</h1>
        <p className="muted">Sign in with the identity service to open the incident queue.</p>

        <form onSubmit={handleSignIn}>
          <p className="muted">
            You will be taken to the AlarmHub identity service. The password stays there — this
            application only ever sees the authorization code that comes back.
          </p>
          <button type="submit">Continue to sign in</button>
        </form>

        {error && <p className="error">{error}</p>}
      </main>
    );
  }

  return (
    <main className="console">
      <header>
        <div>
          <nav className="views">
            <button
              className={view === "incidents" ? "tab active" : "tab"}
              onClick={() => setView("incidents")}
            >
              Incidents
            </button>
            <button
              className={view === "overview" ? "tab active" : "tab"}
              onClick={() => setView("overview")}
            >
              Overview
            </button>
            <button
              className={view === "customers" ? "tab active" : "tab"}
              onClick={() => setView("customers")}
            >
              Customers
            </button>
            <button
              className={view === "notifications" ? "tab active" : "tab"}
              onClick={() => setView("notifications")}
            >
              Notifications
            </button>
          </nav>
          <h1>
            {view === "incidents"
              ? "Incident queue"
              : view === "overview"
                ? "Operations overview"
                : view === "customers"
                  ? "Customers and sites"
                  : "Notification deliveries"}
          </h1>
          {view === "incidents" && (
            <p className="muted">
              {incidents.length} incidents · filtered by {statusFilter.toLowerCase() || "all"}
            </p>
          )}
        </div>
        <div className="actions">
          {view === "incidents" && (
            <select value={statusFilter} onChange={(event) => setStatusFilter(event.target.value)}>
              <option value="Open">Open</option>
              <option value="Acknowledged">Acknowledged</option>
              <option value="Closed">Closed</option>
              <option value="">All</option>
            </select>
          )}
          <button
            className="ghost"
            onClick={() => {
              logout();
              setToken(null);
              setIncidents([]);
              collapseTimeline();
            }}
          >
            Sign out
          </button>
        </div>
      </header>

      {view === "overview" && <Overview token={token} />}

      {view === "customers" && <Customers token={token} />}

      {view === "notifications" && <Notifications token={token} />}

      {view === "incidents" && (
        <>
          <section className="simulator">
            <div>
              <h2>Simulate panel telemetry</h2>
              <p className="muted">
                Fabricates one alarm event; it travels the same ingest → broker → processing path as real hardware.
              </p>
            </div>
            <div className="actions">
              <select value={panelId} onChange={(event) => setPanelId(event.target.value)}>
                {panels.length === 0 && <option value="">No panels registered</option>}
                {panels.map((panel) => (
                  <option key={panel.id} value={panel.id}>
                    {panel.serialNumber} · {panel.model}
                  </option>
                ))}
              </select>
              <button disabled={simulating || !panelId} onClick={() => void handleSimulate()}>
                {simulating ? "Triggering…" : "Trigger test alarm"}
              </button>
              <button className="ghost" onClick={() => setOnboarding((current) => !current)}>
                {onboarding ? "Hide onboarding" : "Register panel"}
              </button>
            </div>
          </section>

          {onboarding && (
            <Onboarding
              token={token}
              onRegistered={(registered) => {
                // Refresh the picker first so the new option exists, then select it for the demo trigger.
                void reloadPanels(token).then(() => setPanelId(registered.id));
              }}
              onClose={() => {
                setOnboarding(false);
                void reloadPanels(token);
              }}
            />
          )}

          {error && <p className="error">{error}</p>}
          {loading && <p className="muted">Loading…</p>}

          <ul className="incidents">
            {incidents.map((incident) => (
              <li
                key={incident.id}
                className={`incident severity-${incident.severity.toLowerCase()}${
                  selectedId === incident.id ? " selected" : ""
                }`}
              >
                <button className="incident-row" onClick={() => void openTimeline(incident.id)}>
                  <div className="incident-main">
                    <span className="badge">{incident.severity}</span>
                    <strong>{incident.title}</strong>
                    <span className="muted">site {incident.siteId.slice(0, 8)}</span>
                  </div>
                  <div className="incident-meta">
                    <span>{new Date(incident.openedAt).toLocaleString()}</span>
                    <span className="status">{incident.status}</span>
                    <span className="chevron">{selectedId === incident.id ? "▾" : "▸"}</span>
                  </div>
                </button>

                {incident.status !== "Closed" && (
                  <div className="incident-actions">
                    {incident.status === "Open" && (
                      <button
                        disabled={busyId === incident.id}
                        onClick={() => void handleAcknowledge(incident.id)}
                      >
                        {busyId === incident.id ? "Working…" : "Acknowledge"}
                      </button>
                    )}
                    {incident.status === "Acknowledged" && (
                      <button
                        className="secondary"
                        disabled={busyId === incident.id}
                        onClick={() => void handleClose(incident.id)}
                      >
                        {busyId === incident.id ? "Working…" : "Close"}
                      </button>
                    )}
                  </div>
                )}

                {selectedId === incident.id && (
                  <div className="timeline-panel">
                    <div className="timeline-header">
                      <span className="muted">Timeline</span>
                      <button className="ghost small" onClick={collapseTimeline}>
                        Hide
                      </button>
                    </div>
                    {timeline.length === 0 && <p className="muted">Loading timeline…</p>}
                    <ol className="timeline">
                      {timeline.map((entry) => (
                        <li key={`${entry.kind}-${entry.at}`}>
                          <span className="timeline-time">{new Date(entry.at).toLocaleTimeString()}</span>
                          <span className={`timeline-kind kind-${entry.kind}`}>{entry.kind}</span>
                          <span>{entry.description}</span>
                        </li>
                      ))}
                    </ol>
                  </div>
                )}
              </li>
            ))}
          </ul>

          {!loading && incidents.length === 0 && <p className="muted">Nothing here. Good news.</p>}
        </>
      )}
    </main>
  );
}