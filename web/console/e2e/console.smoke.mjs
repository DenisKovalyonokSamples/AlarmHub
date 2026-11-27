// End-to-end smoke of the console: sign in, onboard a customer/site/panel, trigger a simulated
// alarm for the new panel, open the timeline and acknowledge it. Screenshots feed the README.
import { chromium } from "playwright";

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });

// The first run on a cold broker can be slow, so give every step a generous budget.
page.setDefaultTimeout(60000);

page.on("console", (message) => console.log(`[browser] ${message.type()}: ${message.text()}`));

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

// 3. Timeline and acknowledgement.
await page.locator(".incident-row").first().click();
await page.waitForSelector(".timeline li", { timeout: 10000 });
console.log(`timeline=${(await page.locator(".timeline .timeline-kind").allInnerTexts()).join(",")}`);
await page.screenshot({ path: "../../docs/console-timeline.png" });

await page.getByRole("button", { name: "Acknowledge" }).first().click();
await page.waitForTimeout(1500);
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

await browser.close();

