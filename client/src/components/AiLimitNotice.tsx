import { useEffect, useState } from "react";
import { Link } from "react-router";
import { Loader2, MailCheck, Sparkles } from "lucide-react";
import { Button, Notice } from "@/components/ui";
import type { AiLimit } from "@/lib/ai-limit";
import { auth } from "@/lib/auth";
import { currentReturnPath, formatPrice, loadProPrices, startProCheckout } from "@/lib/upgrade";

const TITLES: Record<AiLimit["code"], string> = {
  quota_exceeded: "You've reached this month's limit",
  free_capacity_reached: "Free grading is busy today",
  verification_required: "Verify your email to start grading",
  free_allowance_taken: "This email already has a free account",
};

/**
 * Shown in place of a plain error when the plan's allowance refused an AI request: the
 * server's words, plus the way forward. For someone who can upgrade that is Pro, opened
 * straight in Checkout and returning to this page; for an unverified address, a new link.
 */
export function AiLimitNotice({
  limit,
  savedNote,
  onBeforeCheckout,
  id = "ai-limit-notice",
}: {
  limit: AiLimit;
  /** What was kept, such as "Your essay is saved." Only say it when it survives Checkout. */
  savedNote?: string;
  /** Keeps unsaved work before the page leaves for Stripe Checkout. */
  onBeforeCheckout?: () => void;
  id?: string;
}) {
  const canUpgrade = Boolean(limit.upgradeUrl) && limit.code !== "verification_required";
  const [price, setPrice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [resent, setResent] = useState(false);

  useEffect(() => {
    if (!canUpgrade) return;
    let alive = true;
    loadProPrices().then((data) => {
      if (alive && data?.prices.month) setPrice(formatPrice(data.prices.month));
    });
    return () => {
      alive = false;
    };
  }, [canUpgrade]);

  async function upgrade() {
    setBusy(true);
    setError(null);
    onBeforeCheckout?.();
    const failure = await startProCheckout(currentReturnPath());
    if (failure) {
      setError(failure);
      setBusy(false);
    }
  }

  async function resend() {
    setBusy(true);
    setError(null);
    try {
      const res = await fetch("/api/viewer", { headers: { Accept: "application/json" } });
      const { user } = (await res.json()) as { user: { email: string } | null };
      if (!user) throw new Error();
      const result = await auth.sendVerificationEmail({ email: user.email, callbackURL: currentReturnPath() });
      if (result.error) setError(result.error.message || "Could not send the email. Please try again later.");
      else setResent(true);
    } catch {
      setError("Could not send the email. Please try again later.");
    }
    setBusy(false);
  }

  return (
    <Notice
      id={id}
      tone="accent"
      className="bg-surface! border-line! border-l-4 border-l-accent! shadow-card sm:p-5"
      title={TITLES[limit.code]}
      icon={
        limit.code === "verification_required" ? (
          <MailCheck className="w-5 h-5 text-accent" />
        ) : (
          <Sparkles className="w-5 h-5 text-accent" />
        )
      }
      actions={
        limit.code === "verification_required" ? (
          resent ? (
            <p className="text-body text-ink">Check your inbox for a new link.</p>
          ) : (
            <Button size="sm" variant="primary" onClick={resend} disabled={busy}>
              {busy && <Loader2 className="w-3.5 h-3.5 animate-spin" />}
              Resend email
            </Button>
          )
        ) : canUpgrade ? (
          <>
            <Button
              id={`${id}-upgrade`}
              size="sm"
              variant="primary"
              onClick={upgrade}
              disabled={busy}
            >
              {busy && <Loader2 className="w-3.5 h-3.5 animate-spin" />}
              {price ? `Upgrade to Pro · ${price}/month` : "Upgrade to Pro"}
            </Button>
            <Link
              to="/pricing"
              className="text-label text-ink-secondary hover:text-ink underline-offset-2 hover:underline"
            >
              Compare plans
            </Link>
          </>
        ) : undefined
      }
    >
      <p className="text-body text-ink-secondary">
        {limit.message}
        {savedNote ? ` ${savedNote}` : ""}
      </p>
      {error && (
        <p role="alert" className="text-body text-danger mt-2">
          {error}
        </p>
      )}
    </Notice>
  );
}
