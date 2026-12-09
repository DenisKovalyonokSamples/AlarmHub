import { useCallback, useEffect, useState } from "react";
import {
  addContact,
  clearQuietHours,
  renameSite,
  setQuietHours,
  getTimeline,
  listContacts,
  removeContact,
  listIncidents,
  listPanels,
  setArmedState,
  type PortalContact,
  type PortalIncident,
  type PortalPanel,
  type PortalTimelineEntry
} from "./api";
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
  const [expandedIncident, setExpandedIncident] = useState<string | null>(null);
  const [timeline, setTimeline] = useState<PortalTimelineEntry[]>([]);
  const [contacts, setContacts] = useState<Record<string, PortalContact[]>>({});
  const [contactDraft, setContactDraft] = useState<{ siteId: string; name: string; email: string } | null>(null);
  const [siteDraft, setSiteDraft] = useState<{ siteId: string; name: string; quietStart: string; quietEnd: string } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async (accessToken: string) => {
    setLoading(true);
    setError(null);

    try {
      const loadedPanels = await listPanels(accessToken);
      setPanels(loadedPanels);

      const siteIds = [...new Set(loadedPanels.map((panel) => panel.siteId))];
      const loaded = await Promise.all(
        siteIds.map(async (siteId) => [siteId, await listContacts(accessToken, siteId)] as const)
      );
      setContacts(Object.fromEntries(loaded));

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

  // The history polls itself: an alarm that just travelled through the pipeline should appear without
  // the customer reloading the page.
  useEffect(() => {
    if (!token) {
      return;
    }

    const timer = setInterval(() => {
      void listIncidents(token).then(setIncidents).catch(() => undefined);
    }, 10000);

    return () => clearInterval(timer);
  }, [token]);

  /** Opens the timeline of an incident; selecting it again closes the panel. */
  async function toggleIncident(incident: PortalIncident) {
    if (!token) {
      return;
    }

    if (expandedIncident === incident.id) {
      setExpandedIncident(null);
      setTimeline([]);
      return;
    }

    setExpandedIncident(incident.id);
    setError(null);

    try {
      setTimeline(await getTimeline(token, incident.id));
    } catch (caught) {
      setTimeline([]);
      setError(caught instanceof Error ? caught.message : "Loading the incident timeline failed");
    }
  }

  /** Renames a site and refreshes the panel list, which carries the name. */
  async function submitSiteName(siteId: string, name: string) {
    if (!token) {
      return;
    }

    setError(null);

    try {
      await renameSite(token, siteId, name);
      setPanels((current) => current.map((panel) => (panel.siteId === siteId ? { ...panel, siteName: name } : panel)));
      setSiteDraft(null);
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Renaming the site failed");
    }
  }

  /** Saves the quiet window and refreshes the panel that shows it. */
  async function submitQuietHours(siteId: string, start: string, end: string) {
    if (!token) {
      return;
    }

    setError(null);

    try {
      const saved = await setQuietHours(token, siteId, start, end);
      setPanels((current) =>
        current.map((panel) => (panel.siteId === siteId ? { ...panel, siteQuietHours: saved } : panel))
      );
      setSiteDraft(null);
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Saving quiet hours failed");
    }
  }

  /** Removes the quiet window. */
  async function removeQuietHours(siteId: string) {
    if (!token) {
      return;
    }

    setError(null);

    try {
      await clearQuietHours(token, siteId);
      setPanels((current) =>
        current.map((panel) => (panel.siteId === siteId ? { ...panel, siteQuietHours: null } : panel))
      );
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Removing quiet hours failed");
    }
  }

  /** Adds a contact to a site and refreshes that site's list. */
  async function submitContact(siteId: string, name: string, email: string) {
    if (!token) {
      return;
    }

    setError(null);

    try {
      await addContact(token, siteId, name, email);
      setContacts((current) => ({ ...current, [siteId]: [] }));
      const refreshed = await listContacts(token, siteId);
      setContacts((current) => ({ ...current, [siteId]: refreshed }));
      setContactDraft(null);
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Adding the contact failed");
    }
  }

  /** Removes a contact and refreshes that site's list. */
  async function dropContact(siteId: string, contactId: string) {
    if (!token) {
      return;
    }

    setError(null);

    try {
      await removeContact(token, siteId, contactId);
      const refreshed = await listContacts(token, siteId);
      setContacts((current) => ({ ...current, [siteId]: refreshed }));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Removing the contact failed");
    }
  }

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

            <div className="contacts">
              <span className="muted">Alert contacts</span>

              <ul className="contact-list">
                {(contacts[panel.siteId] ?? []).map((contact) => (
                  <li key={contact.id}>
                    <span>{contact.name}</span>
                    <span className="muted">{contact.email}</span>
                    <button
                      className="ghost small"
                      onClick={() => void dropContact(panel.siteId, contact.id)}
                      aria-label={`Remove ${contact.email}`}
                    >
                      Remove
                    </button>
                  </li>
                ))}

                {(contacts[panel.siteId] ?? []).length === 0 && (
                  <li className="muted">Nobody is configured yet; alerts go to the operations desk.</li>
                )}
              </ul>

              {contactDraft?.siteId === panel.siteId ? (
                <form
                  className="contact-form"
                  onSubmit={(event) => {
                    event.preventDefault();
                    void submitContact(panel.siteId, contactDraft.name, contactDraft.email);
                  }}
                >
                  <input
                    placeholder="Name"
                    value={contactDraft.name}
                    onChange={(event) => setContactDraft({ ...contactDraft, name: event.target.value })}
                  />
                  <input
                    placeholder="name@example.com"
                    type="email"
                    required
                    value={contactDraft.email}
                    onChange={(event) => setContactDraft({ ...contactDraft, email: event.target.value })}
                  />
                  <button type="submit">Add</button>
                  <button type="button" className="ghost small" onClick={() => setContactDraft(null)}>
                    Cancel
                  </button>
                </form>
              ) : (
                <button
                  className="ghost small"
                  onClick={() => setContactDraft({ siteId: panel.siteId, name: "", email: "" })}
                >
                  Add contact
                </button>
              )}

              <div className="site-settings">
                <span className="muted">Site settings</span>

                {siteDraft?.siteId === panel.siteId ? (
                  <form
                    className="contact-form"
                    onSubmit={(event) => {
                      event.preventDefault();
                      void submitSiteName(panel.siteId, siteDraft.name);
                    }}
                  >
                    <input
                      placeholder="Site name"
                      value={siteDraft.name}
                      onChange={(event) => setSiteDraft({ ...siteDraft, name: event.target.value })}
                    />
                    <button type="submit">Save name</button>
                    <button type="button" className="ghost small" onClick={() => setSiteDraft(null)}>
                      Cancel
                    </button>
                  </form>
                ) : (
                  <button
                    className="ghost small"
                    onClick={() =>
                      setSiteDraft({
                        siteId: panel.siteId,
                        name: panel.siteName,
                        quietStart: panel.siteQuietHours?.start ?? "23:00",
                        quietEnd: panel.siteQuietHours?.end ?? "07:00"
                      })
                    }
                  >
                    Rename / quiet hours
                  </button>
                )}

                {siteDraft?.siteId === panel.siteId && (
                  <form
                    className="contact-form"
                    onSubmit={(event) => {
                      event.preventDefault();
                      void submitQuietHours(panel.siteId, siteDraft.quietStart, siteDraft.quietEnd);
                    }}
                  >
                    <input
                      type="time"
                      value={siteDraft.quietStart}
                      onChange={(event) => setSiteDraft({ ...siteDraft, quietStart: event.target.value })}
                    />
                    <input
                      type="time"
                      value={siteDraft.quietEnd}
                      onChange={(event) => setSiteDraft({ ...siteDraft, quietEnd: event.target.value })}
                    />
                    <button type="submit">Save quiet hours</button>
                    <button type="button" className="ghost small" onClick={() => void removeQuietHours(panel.siteId)}>
                      Always awake
                    </button>
                  </form>
                )}

                <span className="muted">
                  {panel.siteQuietHours
                    ? `Only alarms between ${panel.siteQuietHours.start} and ${panel.siteQuietHours.end}`
                    : "Alerts around the clock"}
                </span>
              </div>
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
              <button className="incident-head" onClick={() => void toggleIncident(incident)}>
                <span className="badge">{incident.severity}</span>
                <strong>{incident.title}</strong>
                <span className="muted">{new Date(incident.openedAt).toLocaleString()}</span>
                <span className="badge">{incident.status}</span>
                <span className="chevron">{expandedIncident === incident.id ? "▾" : "▸"}</span>
              </button>

              {expandedIncident === incident.id && (
                <ol className="timeline">
                  {timeline.map((entry) => (
                    <li key={`${entry.kind}-${entry.at}`}>
                      <span className="muted">{new Date(entry.at).toLocaleString()}</span>
                      <span className="badge">{entry.kind}</span>
                      <span>{entry.description}</span>
                    </li>
                  ))}
                  {timeline.length === 0 && <li className="muted">No timeline entries.</li>}
                </ol>
              )}
            </li>
          ))}
        </ul>

        {incidents.length === 0 && <p className="muted">No alarms so far. That is the good kind of quiet.</p>}
      </section>
    </main>
  );
}
