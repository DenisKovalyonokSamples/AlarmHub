// End-to-end smoke of the console: sign in, open the timeline, acknowledge the incident,
// then confirm the acknowledgement appears in the timeline of the acknowledged filter.
import { chromium } from "playwright";

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });

page.on("console", (message) => console.log(`[browser] ${message.type()}: ${message.text()}`));

await page.goto("http://localhost:5173/", { waitUntil: "networkidle" });
await page.screenshot({ path: "../../docs/console-signin.png" });

await page.getByRole("button", { name: "Sign in" }).click();
await page.waitForSelector(".incident, .muted", { timeout: 15000 });

// The queue can be empty when everything was acknowledged already; fall back to the full list.
if ((await page.locator(".incident").count()) === 0) {
  await page.locator("select").selectOption("");
  await page.waitForSelector(".incident", { timeout: 10000 });
}

// Open the timeline of the newest incident: device event + opening.
await page.locator(".incident-row").first().click();
await page.waitForSelector(".timeline li", { timeout: 10000 });
console.log(`timeline=${(await page.locator(".timeline .timeline-kind").allInnerTexts()).join(",")}`);
await page.screenshot({ path: "../../docs/console-timeline.png" });

// Acknowledge it; the incident leaves the open queue by design.
const acknowledge = page.getByRole("button", { name: "Acknowledge" }).first();

if (await acknowledge.count()) {
  await acknowledge.click();
  await page.waitForTimeout(1200);
}

// Switch to the acknowledged queue and open the timeline again.
await page.locator("select").selectOption("Acknowledged");
await page.waitForTimeout(1200);
await page.locator(".incident-row").first().click();
await page.waitForSelector(".timeline li", { timeout: 10000 });
console.log(`acknowledged timeline=${(await page.locator(".timeline .timeline-kind").allInnerTexts()).join(",")}`);

await page.screenshot({ path: "../../docs/console-incidents.png" });
await browser.close();

