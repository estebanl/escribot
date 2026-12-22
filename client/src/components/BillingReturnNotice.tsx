import { useSearchParams } from "react-router";
import { CheckCircle2 } from "lucide-react";
import { Notice } from "@/components/ui";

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
      <Notice
        id="billing-return-notice"
        tone={success ? "success" : "info"}
        icon={success ? <CheckCircle2 className="w-4 h-4" /> : undefined}
        onDismiss={dismiss}
      >
        {success
          ? proActive
            ? "Thanks for upgrading. Pro is now active, so you can grade your essay."
            : "Thanks for upgrading. Pro activates as soon as Stripe confirms your payment, usually within a few seconds. Refresh this page if it has not updated."
          : "Checkout was canceled. You have not been charged."}
      </Notice>
    </div>
  );
}
