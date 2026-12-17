import { useSearchParams } from "react-router";
import { CheckCircle2, X } from "lucide-react";

/**
 * After Stripe Checkout sends the student back to the page they upgraded from
 * (?billing=success or ?billing=canceled). Settings and Pricing show their own notices.
 */
export function BillingReturnNotice({ proActive }: { proActive?: boolean }) {
  const [searchParams, setSearchParams] = useSearchParams();
  const billing = searchParams.get("billing");
  if (billing !== "success" && billing !== "canceled") return null;

  function dismiss() {
    const next = new URLSearchParams(searchParams);
    next.delete("billing");
    setSearchParams(next, { replace: true, preventScrollReset: true });
  }

  const success = billing === "success";
  return (
    <div className="max-w-7xl mx-auto px-4 sm:px-6 pt-4">
      <div
        id="billing-return-notice"
        role="status"
        className="text-label p-3 rounded-lg border flex items-start justify-between gap-3"
        style={
          success
            ? {
                backgroundColor: "var(--status-success-soft)",
                color: "var(--status-success)",
                borderColor: "var(--status-success)",
              }
            : undefined
        }
      >
        <span className="flex items-start gap-2">
          {success && <CheckCircle2 className="w-4 h-4 shrink-0 mt-0.5" />}
          {success
            ? proActive
              ? "Thanks for upgrading. Pro is now active, so you can grade your essay."
              : "Thanks for upgrading. Pro activates as soon as Stripe confirms your payment, usually within a few seconds. Refresh this page if it has not updated."
            : "Checkout was canceled. You have not been charged."}
        </span>
        <button type="button" onClick={dismiss} aria-label="Dismiss" className="shrink-0 cursor-pointer opacity-70 hover:opacity-100">
          <X className="w-4 h-4" />
        </button>
      </div>
    </div>
  );
}
