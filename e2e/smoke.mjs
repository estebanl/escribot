/**
 * Browser smoke test: signs up, opens the Essay Builder, writes in it and checks that the
 * text is still there after a reload. The release pipeline runs it against the dev site.
 *
 *   npm ci && BASE_URL=https://dev.escribot.lorolabs.com npm run smoke
 *
 * Uses the installed Google Chrome, or the browser in CHROME_PATH. It creates one throwaway
 * account and deletes it at the end. On a failure it saves smoke-failure.png.
 */
import { randomUUID } from "node:crypto";
import { chromium } from "playwright-core";

const base = (process.env.BASE_URL || "http://localhost:5173").replace(/\/+$/, "");
const password = `smoke-${randomUUID()}`;
const text = `Smoke test sentence ${Date.now()}.`;

const browser = await chromium.launch(
  process.env.CHROME_PATH ? { executablePath: process.env.CHROME_PATH } : { channel: "chrome" },
);
const context = await browser.newContext();
const page = await context.newPage();
// The first request may wait for the site to start from zero.
page.setDefaultTimeout(60_000);

const errors = [];
page.on("pageerror", (error) => errors.push(error.message));

let signedUp = false;
try {
  await page.goto(`${base}/signup`);
  await page.fill("#auth-name", "Smoke Test");
  await page.fill("#auth-email", `smoke-${randomUUID()}@example.com`);
  await page.fill("#auth-password", password);
  await page.click("#auth-submit-button");
  await page.waitForURL((url) => url.pathname !== "/signup");
  signedUp = true;
  console.log("✓ signs up");

  // Skip the welcome questions, which are not what is tested here.
  const onboarded = await context.request.put(`${base}/api/settings`, {
    headers: { origin: base },
    data: { completeOnboarding: true },
  });
  if (!onboarded.ok()) throw new Error(`Skipping the welcome page failed: HTTP ${onboarded.status()}`);

  await page.goto(`${base}/builder`);
  await page.getByRole("heading", { name: "Essay Builder" }).waitFor();
  await page.getByRole("button", { name: "Start writing" }).first().click();
  await page.waitForURL(/\/builder\/.+/);
  console.log("✓ starts a Builder essay");

  const field = page.locator("#sentence0");
  await field.fill(text);
  await page.reload();
  await field.waitFor();
  if ((await field.inputValue()) !== text) throw new Error("The text was lost after a reload.");
  console.log("✓ keeps what was written");

  if (errors.length) throw new Error(`The page reported errors: ${errors.join(" | ")}`);
} catch (error) {
  await page.screenshot({ path: "smoke-failure.png" }).catch(() => {});
  console.error(`✗ ${error.message}`);
  process.exitCode = 1;
} finally {
  if (signedUp) {
    const removed = await context.request
      .post(`${base}/api/auth/delete-user`, { headers: { origin: base }, data: { password } })
      .catch(() => null);
    if (!removed?.ok()) console.warn("The throwaway account was not deleted.");
  }
  await browser.close();
}
