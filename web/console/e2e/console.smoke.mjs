import { fileURLToPath } from "node:url";
// End-to-end smoke of the console: sign in, onboard a customer/site/panel, trigger a simulated
// alarm, walk the incident through acknowledge and close, then browse the directory and deliveries.
//
// The queue is switched to "All" before the lifecycle starts: the incident then stays in the list
// while its status changes, so the test never depends on a filter switch racing a re-render.
import { chromium } from "playwright";

// Screenshots are evidence for a failing run, not documentation: they land in e2e/artifacts, which is
// git-ignored and uploaded by CI. The images the README shows are curated and updated on purpose.
// Resolved against this file, not the shell's working directory, so `node e2e/...` from any folder
// writes to the same place.
const SHOTS = process.env.SCREENSHOT_DIR ?? fileURLToPath(new URL("artifacts", import.meta.url));

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });

// The first run on a cold broker can be slow, so give every step a generous budget.
page.setDefaultTimeout(60000);

page.on("console", (message) => console.log(`[browser] ${message.type()}: ${message.text()}`));
page.on("requestfailed", (request) => console.log(`[failed] ${request.url()} ${request.failure()?.errorText}`));
page.on("response", (response) => {
  if (response.status() >= 400) {
    console.log(`[http ${response.status()}] ${response.url()}`);
  }
});

const timelineKinds = async () =>
  (await page.locator(".timeline .timeline-kind").allInnerTexts()).join(",");

/** Waits until the open timeline shows the given lifecycle entry. */
async function waitForKind(kind) {
  await page.waitForFunction(
    (expected) => document.querySelector(".timeline-panel")?.textContent?.toLowerCase().includes(expected),
    kind.toLowerCase(),
    { timeout: 40000, polling: 500 }
  );
}

await page.goto("http://localhost:5173/", { waitUntil: "networkidle" });
await page.screenshot({ path: `${SHOTS}/console-signin.png` });

// The console no longer collects the password: it sends the browser to the identity host, which
// renders the form. Walking that redirect is part of the smoke, because it is the path every
// operator takes and the one no unit test covers.
await page.getByRole("button", { name: "Continue to sign in" }).click();
await page.waitForURL(/\/connect\/authorize/, { timeout: 30000 });
await page.screenshot({ path: `${SHOTS}/console-identity-signin.png` });

await page.locator("#username").fill("operator@alarmhub.test");
await page.locator("#password").fill("dev");
await page.getByRole("button", { name: "Continue" }).click();

// Back on the console with a code in the URL; the app exchanges it and drops it from history.
await page.waitForURL(/\/auth\/callback/, { timeout: 30000 });
await page.waitForSelector(".simulator", { timeout: 30000 });
console.log(`after sign-in url=${page.url()}`);

// 1. Onboarding: create the customer, the site and a panel with a one-time API key.
await page.getByRole("button", { name: "Register panel" }).click();
await page.getByRole("button", { name: "Create customer" }).click();
await page.getByRole("button", { name: "Create site" }).click();
await page.getByRole("button", { name: "Register panel" }).click();
await page.waitForSelector(".secret code", { timeout: 15000 });

const apiKey = (await page.locator(".secret code").innerText()).trim();
console.log(`panel api key length=${apiKey.length}`);
await page.screenshot({ path: `${SHOTS}/console-onboarding.png` });
await page.getByRole("button", { name: "Done" }).click();

// 2. The new panel is selected; the simulator must add one incident to the queue.
const before = await page.locator(".incident").count();
await page.getByRole("button", { name: "Trigger test alarm" }).click();
await page.waitForFunction(
  (expected) => document.querySelectorAll(".incident").length > expected,
  before,
  { timeout: 90000, polling: 1000 }
);
console.log(`incidents grow from ${before} to ${await page.locator(".incident").count()}`);

// 3. Show every status from now on so the row never disappears mid-lifecycle.
await page.locator("header select").selectOption("");
await page.waitForSelector(".incident-row", { timeout: 20000 });

await page.locator(".incident-row").first().click();
await page.waitForSelector(".timeline .timeline-kind", { timeout: 30000 });
console.log(`timeline=${await timelineKinds()}`);
await page.screenshot({ path: `${SHOTS}/console-timeline.png` });

await page.getByRole("button", { name: "Acknowledge" }).first().click();
await waitForKind("acknowledged");
console.log(`after acknowledge=${await timelineKinds()}`);

await page.getByRole("button", { name: "Close" }).first().click();
await waitForKind("closed");
console.log(`after close=${await timelineKinds()}`);
await page.screenshot({ path: `${SHOTS}/console-incidents.png` });

// 4. Overview: the queue size and reaction times the monitoring centre watches.
await page.getByRole("button", { name: "Overview" }).click();
await page.waitForSelector(".card-value", { timeout: 20000 });
console.log(`overview cards=${await page.locator(".card-value").count()}`);
await page.screenshot({ path: `${SHOTS}/console-overview.png` });

// 5. Directory: customer -> site -> panel, the ownership view the support team uses.
await page.getByRole("button", { name: "Customers" }).click();
await page.waitForSelector(".directory-item", { timeout: 20000 });
await page.locator(".directory-item").first().click();
await page.waitForSelector(".directory-list.nested .directory-item", { timeout: 20000 });
await page.locator(".directory-list.nested .directory-item").first().click();
await page.waitForSelector(".directory-panel", { timeout: 20000 });
console.log(`directory panels=${await page.locator(".directory-panel").count()}`);

// 6. Zones: open the panel, wire one zone and check it is listed.
await page.locator(".directory-panel").first().click();
await page.waitForSelector(".zone-form", { timeout: 20000 });
await page.getByRole("button", { name: "Add zone" }).click();
await page.waitForFunction(
  () => document.querySelector(".zone-list")?.textContent?.toLowerCase().includes("front door"),
  undefined,
  { timeout: 30000, polling: 500 }
);
console.log(`zones=${await page.locator(".zone-list li").count()}`);

// 7. Arming: the operator arms the panel, which is what turns zone activity into an alarm.
await page.getByRole("button", { name: "Arm", exact: true }).click();
await page.waitForSelector(".badge.armed-armed", { timeout: 20000 });
console.log(`armed=${await page.locator(".badge.armed-armed").count()}`);
await page.screenshot({ path: `${SHOTS}/console-zones.png` });
await page.screenshot({ path: `${SHOTS}/console-directory.png` });

// 5. Delivery history: the incident above must have produced at least one sent notification.
await page.getByRole("button", { name: "Notifications" }).click();
await page.waitForSelector(".delivery", { timeout: 20000 });
console.log(`deliveries=${await page.locator(".delivery").count()}`);
await page.screenshot({ path: `${SHOTS}/console-notifications.png` });

// 6. Retry is offered for failed deliveries only; when a failed row exists, redeliver it and check
// that it turns into a sent one.
const retry = page.getByRole("button", { name: "Retry" }).first();

if ((await retry.count()) > 0) {
  await page.screenshot({ path: `${SHOTS}/console-notifications-retry.png` });
  await retry.click();
  await page.waitForFunction(
    () => document.querySelectorAll(".badge.status-failed").length === 0,
    undefined,
    { timeout: 30000, polling: 500 }
  );
  console.log("retried a failed delivery");
}

await browser.close();
