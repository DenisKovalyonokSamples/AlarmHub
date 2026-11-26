// End-to-end smoke of the console: sign in with the development credentials, wait for the
// incident queue and store a screenshot for the project README.
import { chromium } from "playwright";

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1280, height: 800 } });

page.on("console", (message) => console.log(`[browser] ${message.type()}: ${message.text()}`));

await page.goto("http://localhost:5173/", { waitUntil: "networkidle" });
await page.screenshot({ path: "../../docs/console-signin.png" });

await page.getByRole("button", { name: "Sign in" }).click();
await page.waitForSelector(".incident, .muted", { timeout: 15000 });
await page.waitForTimeout(1500);

const title = await page.locator("h1").innerText();
const count = await page.locator(".incident").count();
console.log(`heading="${title}" incidents=${count}`);

await page.screenshot({ path: "../../docs/console-incidents.png" });
await browser.close();
