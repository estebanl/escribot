import { test } from "node:test";
import assert from "node:assert/strict";
import { handle } from "./handler.mjs";

const config = { BUDGET_ID: "test", VALIDATE_ONLY: "false" };
const now = new Date("2026-12-18T10:00:00Z");
function event(costAmount, other = {}) {
  const bill = { costAmount, currencyCode: "CAD", costIntervalStart: "2026-12-01T08:00:00Z", ...other };
  return { attributes: { budgetId: "test" }, data: Buffer.from(JSON.stringify(bill)).toString("base64") };
}
test("ignores forecasts, other budgets, currencies and old periods", async () => {
  for (const message of [event(2.5, { forecastThresholdExceeded: 1 }), event(3.99),
    event(5, { currencyCode: "USD" }), event(5, { costIntervalStart: "2026-11-01T07:00:00Z" }),
    { ...event(5), attributes: { budgetId: "other" } }])
    assert.equal(await handle(message, config, assert.fail, now), "ignored");
});
test("requests only manual zero scaling, with optimistic concurrency", async () => {
  for (const amount of [4, 5]) {
    const calls = [];
    const result = await handle(event(amount), config, async (query, body) => {
      if (!body) return { etag: "current", labels: { "budget-resumed": "2026-11" } };
      calls.push([query, body]);
      return {};
    }, now);
    assert.equal(result, "shutdown requested");
    assert.deepEqual(calls, [["?updateMask=scaling.scalingMode,scaling.manualInstanceCount&validateOnly=false",
      { etag: "current", scaling: { scalingMode: "MANUAL", manualInstanceCount: 0 } }]]);
  }
});
test("duplicates and same-month manual restarts never write", async () => {
  for (const service of [{ scaling: { scalingMode: "MANUAL" } }, { labels: { "budget-resumed": "2026-12" } }])
    await handle(event(4), config, async query => { assert.equal(query, ""); return service; }, now);
});
test("dry run by default and failed updates propagate for retry", async () => {
  await assert.rejects(handle(event(4), { BUDGET_ID: "test" }, async query => {
    if (!query) return { etag: "current" };
    assert.match(query, /validateOnly=true/);
    return { error: {} };
  }, now), /Scaling update failed/);
});
