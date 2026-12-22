// Cloud Billing calendar months start at midnight Pacific time.
const month = new Intl.DateTimeFormat("en-CA", {
  timeZone: "America/Los_Angeles", year: "numeric", month: "2-digit",
});

export async function handle(message, config, api, now = new Date()) {
  if (!config.BUDGET_ID || message?.attributes?.budgetId !== config.BUDGET_ID) return "ignored";
  const bill = JSON.parse(Buffer.from(message.data, "base64").toString());
  const start = new Date(bill.costIntervalStart);
  if (bill.currencyCode !== "CAD" || !Number.isFinite(bill.costAmount) ||
      bill.costAmount < 4 || !(start <= now) || month.format(start) !== month.format(now))
    return "ignored";

  const service = await api("");
  if (service.scaling?.scalingMode === "MANUAL" && !service.scaling.manualInstanceCount)
    return "already stopped";

  // An operator can resume for the rest of this billing month only.
  const period = start.toISOString().slice(0, 7);
  if (service.labels?.["budget-resumed"] === period) return "manual override";
  if (!service.etag) throw new Error("Missing service etag");
  const validate = config.VALIDATE_ONLY !== "false";
  const operation = await api(
    "?updateMask=scaling.scalingMode,scaling.manualInstanceCount&validateOnly=" + validate,
    { etag: service.etag, scaling: { scalingMode: "MANUAL", manualInstanceCount: 0 } },
  );
  if (operation.error) throw new Error("Scaling update failed");
  return validate ? "validated" : "shutdown requested";
}
