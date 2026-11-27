// End-to-end smoke of the console: sign in, onboard a customer/site/panel, trigger a simulated
// alarm, walk the incident through acknowledge and close, then browse the directory.
// Screenshots feed the README.
import { chromium } from "playwright";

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

/**
 * Opens the timeline of the newest incident.
 *
 * The row toggles the timeline, so the helper clicks only when no incident is selected. A queue
 * refresh can also replace the node between click and render, hence the short retry budget.
 */
async function ensureTimelineOpen() {
  for (let attempt = 0; attempt < 6; attempt++) {
    if ((await page.locator(".timeline li").count()) > 0) {
      return;
    }

    // An already selected row is waiting for its timeline response: clicking again would close it.
    if ((await page.locator(".incident.selected").count()) === 0) {
      await page.locator(".incident-row").first().click({ timeout: 10000 }).catch(() => undefined);
    }

    try {
      await page.waitForSelector(".timeline li", { timeout: 5000 });
      return;
    } catch {
      // Retry: the list may still be refreshing.
    }
  }

  throw new Error("the incident timeline did not open");
}

/** Waits until the open timeline shows the given lifecycle entry. */
async function waitForKind(kind) {
  await page.waitForFunction(
    (expected) => document.querySelector(".timeline")?.textContent?.toLowerCase().includes(expected),
    kind.toLowerCase(),
    { timeout: 30000, polling: 500 }
  );
}

await page.goto("http://localhost:5173/", { waitUntil: "networkidle" });
await page.screenshot({ path: "../../docs/console-signin.png" });

await page.getByRole("button", { name: "Sign in" }).click();
await page.waitForSelector(".simulator", { timeout: 15000 });

// 1. Onboarding: create the customer, the site and a panel with a one-time API key.
await page.getByRole("button", { name: "Register panel" }).click();
await page.getByRole("button", { name: "Create customer" }).click();
await page.getByRole("button", { name: "Create site" }).click();
await page.getByRole("button", { name: "Register panel" }).click();
await page.waitForSelector(".secret code", { timeout: 15000 });

const apiKey = (await page.locator(".secret code").innerText()).trim();
console.log(`panel api key length=${apiKey.length}`);
await page.screenshot({ path: "../../docs/console-onboarding.png" });
await page.getByRole("button", { name: "Done" }).click();

// 2. The new panel is selected; the simulator must add one open incident to the queue.
const before = await page.locator(".incident").count();
await page.getByRole("button", { name: "Trigger test alarm" }).click();
await page.waitForFunction(
  (expected) => document.querySelectorAll(".incident").length > expected,
  before,
  { timeout: 90000, polling: 1000 }
);
console.log(`incidents grow from ${before} to ${await page.locator(".incident").count()}`);

// 3. Timeline, acknowledgement and closure: the full operator lifecycle.
await ensureTimelineOpen();
console.log(`timeline=${await timelineKinds()}`);
await page.screenshot({ path: "../../docs/console-timeline.png" });

await page.getByRole("button", { name: "Acknowledge" }).first().click();

// "All" keeps the incident in the list across transitions; the current filter hides it after each step.
await page.locator("header select").selectOption("");
await page.waitForTimeout(1500);
await ensureTimelineOpen();
await waitForKind("acknowledged");
console.log(`after acknowledge=${await timelineKinds()}`);

await page.getByRole("button", { name: "Close" }).first().click();
await waitForKind("closed");
console.log(`after close=${await timelineKinds()}`);
await page.screenshot({ path: "../../docs/console-incidents.png" });

// 4. Directory: customer -> site -> panel, the ownership view the support team uses.
await page.getByRole("button", { name: "Customers" }).click();
await page.waitForSelector(".directory-item", { timeout: 20000 });
await page.locator(".directory-item").first().click();
await page.waitForSelector(".directory-list.nested .directory-item", { timeout: 20000 });
await page.locator(".directory-list.nested .directory-item").first().click();
await page.waitForSelector(".directory-panel", { timeout: 20000 });
console.log(`directory panels=${await page.locator(".directory-panel").count()}`);
await page.screenshot({ path: "../../docs/console-directory.png" });

// 5. Delivery history: the incident above must have produced at least one sent notification.
await page.getByRole("button", { name: "Notifications" }).click();
await page.waitForSelector(".delivery", { timeout: 20000 });
console.log(`deliveries=${await page.locator(".delivery").count()}`);
await page.screenshot({ path: "../../docs/console-notifications.png" });

await browser.close();


