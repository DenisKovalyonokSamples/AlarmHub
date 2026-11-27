// End-to-end smoke of the console: sign in, trigger a simulated alarm, watch it appear in the queue,
// open the timeline and acknowledge it. Screenshots feed the README.
import { chromium } from "playwright";

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });

page.on("console", (message) => console.log(`[browser] ${message.type()}: ${message.text()}`));

await page.goto("http://localhost:5173/", { waitUntil: "networkidle" });
await page.screenshot({ path: "../../docs/console-signin.png" });

await page.getByRole("button", { name: "Sign in" }).click();
await page.waitForSelector(".simulator", { timeout: 15000 });

// The simulator goes through ingest -> broker -> processing, so the queue grows by one open incident.
const before = await page.locator(".incident").count();
await page.getByRole("button", { name: "Trigger test alarm" }).click();
await page.waitForFunction(
  (expected) => document.querySelectorAll(".incident").length > expected,
  before,
  { timeout: 20000 }
);
console.log(`incidents grow from ${before} to ${await page.locator(".incident").count()}`);

await page.locator(".incident-row").first().click();
await page.waitForSelector(".timeline li", { timeout: 10000 });
console.log(`timeline=${(await page.locator(".timeline .timeline-kind").allInnerTexts()).join(",")}`);
await page.screenshot({ path: "../../docs/console-timeline.png" });

await page.getByRole("button", { name: "Acknowledge" }).first().click();
await page.waitForTimeout(1500);
await page.screenshot({ path: "../../docs/console-incidents.png" });

await browser.close();
