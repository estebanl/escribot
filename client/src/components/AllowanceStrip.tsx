import { useState } from "react";
import { Link } from "react-router";
import { AlertTriangle, MailCheck, Sparkles } from "lucide-react";
import { Button, buttonVariants, Card, Notice } from "@/components/ui";
import { auth } from "@/lib/auth";

/** This month's graded essays, as GET /api/pages/studio reports them. */
export interface Allowance {
  plan: "free" | "pro" | "owner";
  keySource: "platform" | "user" | "none";
  used: number;
  /** null = unlimited. */
  limit: number | null;
  resetsAt: string;
  verificationRequired: boolean;
  canUpgrade: boolean;
  proEvaluationsPerMonth: number | null;
}

function monthName(iso: string) {
  // resetsAt is the 1st of next month (UTC); the allowance belongs to the month before it.
  const d = new Date(iso);
  d.setUTCDate(0);
  return d.toLocaleDateString(undefined, { month: "long", timeZone: "UTC" });
}

/**
 * One line on the home page about the plan's graded essays. Free sees how many are left
 * and a way to Pro; an unverified address is asked to verify first. Pro, owners and
 * people on their own key see nothing: they have no allowance to watch.
 */
export function AllowanceStrip({ allowance, email }: { allowance: Allowance; email: string }) {
  const [resent, setResent] = useState<"idle" | "busy" | "sent" | "failed">("idle");

  if (allowance.keySource === "none") {
    return (
      <Notice
        id="allowance-strip"
        tone="warm"
        className="bg-surface! border-line! shadow-card"
        icon={<AlertTriangle className="w-4 h-4 text-warm" />}
      >
        <p className="text-body text-ink-secondary">
          <strong className="text-ink font-semibold">Grading is unavailable right now.</strong> We&apos;re on it.
          You can keep writing and grade your essay later.
        </p>
      </Notice>
    );
  }

  if (allowance.keySource !== "platform" || allowance.plan !== "free") return null;

  if (allowance.verificationRequired) {
    async function resend() {
      setResent("busy");
      const result = await auth.sendVerificationEmail({ email, callbackURL: "/" }).catch(() => null);
      setResent(result && !result.error ? "sent" : "failed");
    }
    return (
      <Card
        id="allowance-strip"
        padding="sm"
        radius="xl"
        className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 border-l-4 border-l-accent"
      >
        <div className="flex items-start gap-3">
          <MailCheck className="w-4 h-4 text-accent shrink-0 mt-0.5" />
          <p className="text-body text-ink-secondary">
            <strong className="text-ink font-semibold">Verify your email to start grading.</strong>{" "}
            {resent === "sent"
              ? "We sent a new link. Check your inbox."
              : resent === "failed"
                ? "We couldn't send the email. Please try again later."
                : "Open the link we sent you, and your free graded essays are ready."}
          </p>
        </div>
        {resent !== "sent" && (
          <Button
            id="resend-verification-button"
            size="sm"
            variant="secondary"
            className="shrink-0"
            onClick={resend}
            disabled={resent === "busy"}
          >
            Resend email
          </Button>
        )}
      </Card>
    );
  }

  if (allowance.limit === null) return null;
  const left = Math.max(0, allowance.limit - allowance.used);
  const month = monthName(allowance.resetsAt);
  const out = left === 0;

  return (
    <Card
      id="allowance-strip"
      padding="none"
      radius="xl"
      className={`px-4 py-3 flex flex-col sm:flex-row sm:items-center justify-between gap-2 ${
        out ? "border-l-4 border-l-accent" : ""
      }`}
    >
      <p className="text-body text-ink-secondary">
        {out ? (
          <>
            <strong className="text-ink font-semibold">You&apos;ve used this month&apos;s free graded essays.</strong>{" "}
            They come back on{" "}
            {new Date(allowance.resetsAt).toLocaleDateString(undefined, { month: "long", day: "numeric", timeZone: "UTC" })}.
          </>
        ) : (
          <>
            <span className="font-mono text-ink">{left}</span> of {allowance.limit} free graded{" "}
            {allowance.limit === 1 ? "essay" : "essays"} left in {month}.
          </>
        )}
      </p>
      {allowance.canUpgrade &&
        (out ? (
          <Link
            to="/pricing"
            id="allowance-upgrade-link"
            className={buttonVariants({ variant: "primary", size: "sm", className: "shrink-0" })}
          >
            <Sparkles className="w-3.5 h-3.5" />
            Upgrade to Pro
          </Link>
        ) : (
          <Link
            to="/pricing"
            id="allowance-upgrade-link"
            className="text-label font-medium text-accent hover:underline underline-offset-2 shrink-0"
          >
            {allowance.proEvaluationsPerMonth === null
              ? "Get Pro for unlimited essays"
              : `Get Pro for ${allowance.proEvaluationsPerMonth} a month`}
          </Link>
        ))}
    </Card>
  );
}
