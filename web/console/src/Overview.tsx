import { useEffect, useState } from "react";
import { getIncidentMetrics, type IncidentMetrics } from "./api";

/**
 * Operations overview: queue size, reaction times and service-level breaches.
 *
 * The numbers refresh on their own so the screen can stay open on a wall display in the monitoring
 * centre without anyone reloading it.
 */
export function Overview({ token }: { token: string }) {
  const [metrics, setMetrics] = useState<IncidentMetrics | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let active = true;

    async function load() {
      try {
        const loaded = await getIncidentMetrics(token);

        if (active) {
          setMetrics(loaded);
          setError(null);
        }
      } catch (caught) {
        if (active) {
          setError(caught instanceof Error ? caught.message : "Loading the metrics failed");
        }
      }
    }

    void load();
    const timer = setInterval(() => void load(), 15000);

    return () => {
      active = false;
      clearInterval(timer);
    };
  }, [token]);

  if (!metrics) {
    return (
      <section className="overview">
        {error ? <p className="error">{error}</p> : <p className="muted">Loading metrics…</p>}
      </section>
    );
  }

  const maxSeverity = Math.max(...metrics.bySeverity.map((item) => item.count), 1);

  return (
    <section className="overview">
      {error && <p className="error">{error}</p>}

      <div className="cards">
        <article className="card">
          <span className="card-label">Open</span>
          <strong className="card-value">{metrics.open}</strong>
          <span className="muted">waiting for an operator</span>
        </article>
        <article className={`card${metrics.breachedOpen > 0 ? " card-alert" : ""}`}>
          <span className="card-label">Breached</span>
          <strong className="card-value">{metrics.breachedOpen}</strong>
          <span className="muted">open longer than 30 minutes</span>
        </article>
        <article className="card">
          <span className="card-label">Acknowledged</span>
          <strong className="card-value">{metrics.acknowledged}</strong>
          <span className="muted">being worked on</span>
        </article>
        <article className="card">
          <span className="card-label">Closed</span>
          <strong className="card-value">{metrics.closed}</strong>
          <span className="muted">resolved in the last 30 days</span>
        </article>
      </div>

      <div className="cards">
        <article className="card">
          <span className="card-label">Average acknowledge</span>
          <strong className="card-value">
            {metrics.averageAcknowledgeMinutes === null ? "—" : `${metrics.averageAcknowledgeMinutes} min`}
          </strong>
          <span className="muted">from alarm to operator pickup</span>
        </article>
        <article className="card">
          <span className="card-label">Average close</span>
          <strong className="card-value">
            {metrics.averageCloseMinutes === null ? "—" : `${metrics.averageCloseMinutes} min`}
          </strong>
          <span className="muted">from alarm to resolution</span>
        </article>
        <article className="card">
          <span className="card-label">Oldest open</span>
          <strong className="card-value">
            {metrics.oldestOpenMinutes === null ? "—" : `${Math.round(metrics.oldestOpenMinutes)} min`}
          </strong>
          <span className="muted">age of the oldest incident still open</span>
        </article>
        <article className="card">
          <span className="card-label">Total</span>
          <strong className="card-value">{metrics.total}</strong>
          <span className="muted">incidents in the window</span>
        </article>
      </div>

      <div className="severities">
        <h2>By severity</h2>
        {metrics.bySeverity.length === 0 && <p className="muted">No incidents in the window.</p>}
        {metrics.bySeverity.map((item) => (
          <div key={item.severity} className="severity-row">
            <span className="severity-name">{item.severity}</span>
            <div className="severity-bar">
              <span style={{ width: `${(item.count / maxSeverity) * 100}%` }} />
            </div>
            <span className="muted">{item.count}</span>
          </div>
        ))}
      </div>
    </section>
  );
}
