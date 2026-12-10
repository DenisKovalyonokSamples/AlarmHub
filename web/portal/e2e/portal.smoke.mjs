import { fileURLToPath } from "node:url";
﻿// End-to-end smoke of the customer portal: seed a customer with a panel, push one alarm through the
// real ingest pipeline, then sign in, arm the panel and open the incident timeline.
import { chromium } from "playwright";

// Screenshots are evidence for a failing run, not documentation: they land in e2e/artifacts, which is
// git-ignored and uploaded by CI. The images the README shows are curated and updated on purpose.
// Resolved against this file, not the shell's working directory, so `node e2e/...` from any folder
// writes to the same place.
const SHOTS = process.env.SCREENSHOT_DIR ?? fileURLToPath(new URL("artifacts", import.meta.url));

const API = "http://localhost:5080";
const INGEST = "http://localhost:5081";
const IDENTITY = "http://localhost:5082";
const PORTAL = "http://localhost:5174";

const email = `portal+${Date.now()}@alarmhub.test`;
const password = "dev";

/** Client-credentials token used only to arrange the test data. */
async function serviceToken() {
  const response = await fetch(`${IDENTITY}/connect/token`, {
    method: "POST",
    headers: { "Content-Type": "application/x-www-form-urlencoded" },
    body: new URLSearchParams({
      grant_type: "client_credentials",
      client_id: "alarmhub-console",
      client_secret: "dev-secret-change-me",
      scope: "alarms.read alarms.write"
    })
  });

  if (!response.ok) {
    throw new Error(`Service token failed with ${response.status}`);
  }

  return (await response.json()).access_token;
}

async function seed() {
  const token = await serviceToken();
  const headers = { Authorization: `Bearer ${token}`, "Content-Type": "application/json" };

  const post = async (path, body) => {
    const response = await fetch(`${API}${path}`, { method: "POST", headers, body: JSON.stringify(body) });

    if (!response.ok) {
      throw new Error(`${path} failed with ${response.status}`);
    }

    return response.json();
  };

  const customer = await post("/api/customers", { name: "Portal Demo", email });
  const site = await post("/api/sites", {
    customerId: customer.id,
    name: "Casa del cliente",
    street: "Calle Larios 10",
    city: "Malaga",
    postalCode: "29005",
    countryCode: "ES",
    timeZoneId: "Europe/Madrid"
  });

  const panel = await post("/api/panels", {
    siteId: site.id,
    serialNumber: `PORTAL-${Date.now()}`,
    model: "SectorPro 4G"
  });

  // One real alarm through ingest -> broker -> processing, so the portal has history to show.
  const event = {
    eventId: crypto.randomUUID(),
    panelId: panel.id,
    occurredAt: new Date().toISOString(),
    type: "AlarmTriggered",
    sequenceNumber: 1,
    payload: { zone: "1" }
  };

  const ingestResponse = await fetch(`${INGEST}/device-events`, {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-Panel-Key": panel.apiKey },
    body: JSON.stringify(event)
  });

  if (!ingestResponse.ok) {
    throw new Error(`Ingest failed with ${ingestResponse.status}`);
  }
}

await seed();

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1100, height: 800 } });
page.setDefaultTimeout(60000);

page.on("requestfailed", (request) => console.log(`[failed] ${request.url()} ${request.failure()?.errorText}`));
page.on("response", (response) => {
  if (response.status() >= 400) {
    console.log(`[http ${response.status()}] ${response.url()}`);
  }
});

await page.goto(PORTAL, { waitUntil: "networkidle" });
await page.screenshot({ path: `${SHOTS}/portal-signin.png` });

await page.getByRole("button", { name: "Sign in" }).click();
await page.waitForURL(/\/connect\/authorize/, { timeout: 30000 });
await page.locator("#username").fill(email);
await page.locator("#password").fill(password);
await page.getByRole("button", { name: "Continue" }).click();

await page.waitForURL(/\/auth\/callback/, { timeout: 30000 });
await page.waitForSelector(".panel", { timeout: 30000 });
console.log(`panels=${await page.locator(".panel").count()}`);

// The alarm travels through the broker; the history appears once processing stored the incident.
await page.waitForFunction(
  () => document.querySelectorAll(".history .incident").length > 0,
  undefined,
  { timeout: 90000, polling: 1000 }
);
console.log(`history items=${await page.locator(".history .incident").count()}`);

await page.getByRole("button", { name: "Arm", exact: true }).first().click();
await page.waitForSelector(".badge.armed-armed", { timeout: 30000 });
console.log(await page.locator(".panel-meta").first().innerText());

// Expanding the incident proves the customer sees the same timeline the operators do.
await page.locator(".history .incident-head").first().click();

// Entries carry a kind badge; the placeholder row does not, so wait for a real entry.
await page.waitForSelector(".history .timeline .badge", { timeout: 30000 });
console.log(`timeline entries=${await page.locator(".history .timeline li").count()}`);
console.log(`page errors=${(await page.locator(".error").allInnerTexts()).join(" | ")}`);

await page.screenshot({ path: `${SHOTS}/portal-history.png` });

// Alert contacts: add one through the form and check it lands in the list.
await page.getByRole("button", { name: "Add contact" }).first().click();
await page.locator(".contact-form input[placeholder='Name']").fill("Night guard");
await page.locator(".contact-form input[type='email']").fill(`guard+${Date.now()}@alarmhub.test`);
await page.locator(".contact-form button[type='submit']").click();
await page.waitForSelector(".contact-list li:has-text('Night guard')", { timeout: 30000 });
console.log(`contacts=${await page.locator(".contact-list li").count()}`);

await page.screenshot({ path: `${SHOTS}/portal-contacts.png` });
await browser.close();


