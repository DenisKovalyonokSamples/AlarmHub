import { useState } from "react";
import { createCustomer, createPanel, createSite, type RegisteredPanel } from "./api";

type Step = "customer" | "site" | "panel" | "done";

/**
 * Three-step onboarding: customer → site → panel.
 *
 * The wizard exists so a demo can start from an empty database without PowerShell scripts. The panel
 * API key is shown exactly once, because the API stores only its salted hash.
 */
export function Onboarding({
  token,
  onClose,
  onRegistered
}: {
  token: string;
  onClose: () => void;
  onRegistered?: (panel: RegisteredPanel) => void;
}) {
  const [step, setStep] = useState<Step>("customer");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const [customerName, setCustomerName] = useState("Nordic Homes");
  // The API rejects duplicate e-mails, so every demo run gets a unique contact address.
  const [customerEmail, setCustomerEmail] = useState(
    `ops+${Math.floor(Math.random() * 100000)}@nordichomes.example`
  );

  const [siteName, setSiteName] = useState("Málaga office");
  const [street, setStreet] = useState("Calle Larios 1");
  const [city, setCity] = useState("Málaga");
  const [postalCode, setPostalCode] = useState("29005");
  const [countryCode, setCountryCode] = useState("ES");
  const [timeZoneId, setTimeZoneId] = useState("Europe/Madrid");

  const [serialNumber, setSerialNumber] = useState("SECTOR-" + Math.floor(Math.random() * 9000 + 1000));
  const [model, setModel] = useState("SectorPro 4G");

  const [customerId, setCustomerId] = useState<string | null>(null);
  const [siteId, setSiteId] = useState<string | null>(null);
  const [panel, setPanel] = useState<RegisteredPanel | null>(null);

  async function submitCustomer(event: React.FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);

    try {
      const customer = await createCustomer(token, customerName, customerEmail);
      setCustomerId(customer.id);
      setStep("site");
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Creating the customer failed");
    } finally {
      setBusy(false);
    }
  }

  async function submitSite(event: React.FormEvent) {
    event.preventDefault();

    if (!customerId) {
      return;
    }

    setBusy(true);
    setError(null);

    try {
      const site = await createSite(token, {
        customerId,
        name: siteName,
        street,
        city,
        postalCode,
        countryCode,
        timeZoneId
      });
      setSiteId(site.id);
      setStep("panel");
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Creating the site failed");
    } finally {
      setBusy(false);
    }
  }

  async function submitPanel(event: React.FormEvent) {
    event.preventDefault();

    if (!siteId) {
      return;
    }

    setBusy(true);
    setError(null);

    try {
      const registered = await createPanel(token, siteId, serialNumber, model);
      setPanel(registered);
      setStep("done");
      onRegistered?.(registered);
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : "Registering the panel failed");
    } finally {
      setBusy(false);
    }
  }

  return (
    <section className="onboarding">
      <header>
        <div>
          <h2>Register a panel</h2>
          <p className="muted">
            Step{" "}
            {step === "customer" ? "1 of 3 · customer" : step === "site" ? "2 of 3 · site" : "3 of 3 · panel"}
          </p>
        </div>
        <button className="ghost" onClick={onClose}>
          Close
        </button>
      </header>

      {step === "customer" && (
        <form onSubmit={submitCustomer}>
          <label>
            Customer name
            <input value={customerName} onChange={(event) => setCustomerName(event.target.value)} required />
          </label>
          <label>
            Contact e-mail
            <input
              type="email"
              value={customerEmail}
              onChange={(event) => setCustomerEmail(event.target.value)}
              required
            />
          </label>
          <button type="submit" disabled={busy}>
            {busy ? "Saving…" : "Create customer"}
          </button>
        </form>
      )}

      {step === "site" && (
        <form onSubmit={submitSite}>
          <label>
            Site name
            <input value={siteName} onChange={(event) => setSiteName(event.target.value)} required />
          </label>
          <label>
            Street
            <input value={street} onChange={(event) => setStreet(event.target.value)} required />
          </label>
          <div className="row">
            <label>
              City
              <input value={city} onChange={(event) => setCity(event.target.value)} required />
            </label>
            <label>
              Postal code
              <input value={postalCode} onChange={(event) => setPostalCode(event.target.value)} required />
            </label>
          </div>
          <div className="row">
            <label>
              Country
              <input value={countryCode} maxLength={2} onChange={(event) => setCountryCode(event.target.value)} required />
            </label>
            <label>
              Time zone
              <input value={timeZoneId} onChange={(event) => setTimeZoneId(event.target.value)} required />
            </label>
          </div>
          <button type="submit" disabled={busy}>
            {busy ? "Saving…" : "Create site"}
          </button>
        </form>
      )}

      {step === "panel" && (
        <form onSubmit={submitPanel}>
          <label>
            Serial number
            <input value={serialNumber} onChange={(event) => setSerialNumber(event.target.value)} required />
          </label>
          <label>
            Model
            <input value={model} onChange={(event) => setModel(event.target.value)} required />
          </label>
          <button type="submit" disabled={busy}>
            {busy ? "Registering…" : "Register panel"}
          </button>
        </form>
      )}

      {step === "done" && panel && (
        <div className="secret">
          <p>
            Panel <strong>{panel.serialNumber}</strong> registered. The API key is shown once — copy it now.
          </p>
          <code>{panel.apiKey}</code>
          <button
            onClick={() => {
              void navigator.clipboard.writeText(panel.apiKey);
            }}
          >
            Copy key
          </button>
          <button className="ghost" onClick={onClose}>
            Done
          </button>
        </div>
      )}

      {error && <p className="error">{error}</p>}
    </section>
  );
}
