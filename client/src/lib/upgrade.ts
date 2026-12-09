import type { BillingInterval, PriceDisplay } from "@/lib/billing";

interface PricesData {
  billingEnabled: boolean;
  prices: Partial<Record<BillingInterval, PriceDisplay>>;
}

let pricesRequest: Promise<PricesData | null> | null = null;

/** Pro's prices (GET /api/billing/prices), loaded once per page view. */
export function loadProPrices(): Promise<PricesData | null> {
  if (!pricesRequest) {
    pricesRequest = fetch("/api/billing/prices", { headers: { Accept: "application/json" } })
      .then((res) => (res.ok ? (res.json() as Promise<PricesData>) : null))
      .catch(() => null);
    pricesRequest.then((p) => {
      if (!p) pricesRequest = null;
    });
  }
  return pricesRequest;
}

export function formatPrice(p: PriceDisplay) {
  return new Intl.NumberFormat(undefined, {
    style: "currency",
    currency: p.currency.toUpperCase(),
    minimumFractionDigits: p.unitAmount % 100 === 0 ? 0 : 2,
  }).format(p.unitAmount / 100);
}

/** The page the student is on, without a billing=... left over from an earlier checkout. */
export function currentReturnPath(): string {
  const url = new URL(window.location.href);
  url.searchParams.delete("billing");
  return `${url.pathname}${url.search}`;
}

/**
 * Starts Stripe Checkout for Pro and sends the browser there. Checkout comes back to
 * `returnTo` (a path on this site) with ?billing=success or ?billing=canceled.
 * Resolves to an error message when checkout could not start.
 */
export async function startProCheckout(returnTo: string, interval: BillingInterval = "month"): Promise<string> {
  try {
    const res = await fetch("/api/billing/checkout", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ interval, returnTo }),
    });
    const data = await res.json().catch(() => ({}));
    if (!res.ok || !data.url) return data.error || "Could not start checkout. Please try again.";
    window.location.href = data.url;
    return "";
  } catch {
    return "Network error. Please try again.";
  }
}
