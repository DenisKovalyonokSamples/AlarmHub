// End-to-end smoke of the customer portal: seed a customer with one panel through the API, sign in
// through the identity host, arm the panel from the portal and keep a screenshot for the README.
import { chromium } from "playwright";

const API = "http://localhost:5080";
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

  await post("/api/panels", { siteId: site.id, serialNumber: `PORTAL-${Date.now()}`, model: "SectorPro 4G" });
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
await page.screenshot({ path: "../../docs/portal-signin.png" });

await page.getByRole("button", { name: "Sign in" }).click();
await page.waitForURL(/\/connect\/authorize/, { timeout: 30000 });
await page.locator("#username").fill(email);
await page.locator("#password").fill(password);
await page.getByRole("button", { name: "Continue" }).click();

await page.waitForURL(/\/auth\/callback/, { timeout: 30000 });
await page.waitForSelector(".panel", { timeout: 30000 });
console.log(`panels=${await page.locator(".panel").count()}`);

// The history is secondary but must render for the customer as well.
await page.waitForSelector(".history", { timeout: 20000 });
console.log(`history items=${await page.locator(".history .incident").count()}`);

await page.getByRole("button", { name: "Arm", exact: true }).first().click();
await page.waitForSelector(".badge.armed-armed", { timeout: 30000 });
console.log(await page.locator(".panel-meta").first().innerText());

await page.screenshot({ path: "../../docs/portal-armed.png" });
await browser.close();

