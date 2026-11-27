import { useEffect, useState } from "react";
import { listNotifications, type Notification } from "./api";

/**
 * Delivery history: what the customer was told and whether it left the building.
 *
 * Support uses it to answer "did the client get the alarm e-mail" without opening the database.
 */
export function Notifications({ token }: { token: string }) {
  const [notifications, setNotifications] = useState<Notification[]>([]);
  const [status, setStatus] = useState<string>("");
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    listNotifications(token, status || undefined)
      .then(setNotifications)
      .catch((caught: unknown) =>
        setError(caught instanceof Error ? caught.message : "Loading notifications failed"));
  }, [token, status]);

  return (
    <section className="deliveries">
      <header>
        <h2>Notification deliveries</h2>
        <select value={status} onChange={(event) => setStatus(event.target.value)}>
          <option value="">All statuses</option>
          <option value="Pending">Pending</option>
          <option value="Sent">Sent</option>
          <option value="Failed">Failed</option>
        </select>
      </header>

      {error && <p className="error">{error}</p>}

      <ul className="directory-list">
        {notifications.map((notification) => (
          <li key={notification.id} className="delivery">
            <div className="delivery-main">
              <span className={`badge status-${notification.status.toLowerCase()}`}>{notification.status}</span>
              <strong>{notification.subject}</strong>
              <span className="muted">{notification.recipient}</span>
            </div>
            <div className="delivery-meta">
              <span className="muted">{notification.channel}</span>
              <span className="muted">
                {notification.sentAt ? new Date(notification.sentAt).toLocaleString() : "not sent yet"}
              </span>
              {notification.lastError && <span className="error">{notification.lastError}</span>}
            </div>
          </li>
        ))}
      </ul>

      {notifications.length === 0 && !error && <p className="muted">No deliveries recorded yet.</p>}
    </section>
  );
}
