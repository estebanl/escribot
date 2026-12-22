import { useState } from "react";
import { useNavigate } from "react-router";
import { AlertTriangle, Download, Trash2 } from "lucide-react";
import { auth } from "@/lib/auth";
import { Button, buttonVariants, Card } from "@/components/ui";

export function AccountPanel({
  name,
  email,
  hasPassword,
  hasSubscription,
}: {
  name: string;
  email: string;
  hasPassword: boolean;
  hasSubscription: boolean;
}) {
  const navigate = useNavigate();
  const [confirming, setConfirming] = useState(false);
  const [confirmText, setConfirmText] = useState("");
  const [password, setPassword] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function handleDelete(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    const res = await auth.deleteUser(hasPassword ? { password } : {});
    if (res.error) {
      const code = res.error.code;
      setError(
        code === "INVALID_PASSWORD"
          ? "That password is not correct."
          : code === "SESSION_NOT_FRESH"
          ? "For your security, sign out and sign in again, then delete your account within 24 hours."
          : res.error.message || "Could not delete your account. Please try again."
      );
      setBusy(false);
      return;
    }
    navigate("/?deleted=1");
  }

  return (
    <section
      id="account-panel"
      className="max-w-3xl mx-auto px-4 sm:px-6 pt-7 pb-10 space-y-6"
      aria-labelledby="account-heading"
    >
      <Card padding="lg" className="space-y-5">
        <div>
          <h2 id="account-heading" className="font-serif text-heading font-semibold text-ink">
            Account &amp; Privacy
          </h2>
          <p className="text-body text-ink-secondary mt-1">
            Signed in as <span className="font-medium text-ink">{name}</span> ({email}).
          </p>
        </div>

        <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 pt-4 border-t border-line">
          <div>
            <p className="text-body font-medium text-ink">Download all your data</p>
            <p className="text-label text-ink-secondary">
              Your account details, settings, essays, feedback, Vault, drills and AI usage,
              as one JSON file.
            </p>
          </div>
          <a
            id="export-data-button"
            href="/api/account/export"
            download
            className={buttonVariants({ variant: "secondary", className: "shrink-0" })}
          >
            <Download className="w-4 h-4" />
            Download my data
          </a>
        </div>

        <div className="pt-4 border-t border-line space-y-3">
          <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
            <div>
              <p className="text-body font-medium text-ink">Delete account</p>
              <p className="text-label text-ink-secondary">
                Permanently erases your account and everything in it. This cannot be undone.
              </p>
            </div>
            {!confirming && (
              <Button
                id="delete-account-button"
                variant="secondary"
                onClick={() => setConfirming(true)}
                className="shrink-0 border-danger! text-danger! hover:bg-danger-soft!"
              >
                <Trash2 className="w-4 h-4" />
                Delete account
              </Button>
            )}
          </div>

          {confirming && (
            <form
              id="delete-account-form"
              onSubmit={handleDelete}
              className="space-y-3 p-4 rounded-lg border border-danger bg-danger-soft"
            >
              <p className="flex items-start gap-2 text-body text-ink">
                <AlertTriangle className="w-4 h-4 shrink-0 mt-0.5 text-danger" />
                <span>
                  All essays, examiner feedback, Vault items, drills and uploaded images will be
                  deleted.
                  {hasSubscription &&
                    " Your Pro subscription will be cancelled immediately, without a refund for the current period."}{" "}
                  Download your data first if you want a copy.
                </span>
              </p>
              {hasPassword && (
                <div>
                  <label htmlFor="delete-password" className="block text-label font-medium text-ink-secondary mb-1">
                    Your password
                  </label>
                  <input
                    id="delete-password"
                    type="password"
                    required
                    autoComplete="current-password"
                    value={password}
                    onChange={(e) => setPassword(e.target.value)}
                    className="field w-full"
                  />
                </div>
              )}
              <div>
                <label htmlFor="delete-confirm" className="block text-label font-medium text-ink-secondary mb-1">
                  Type DELETE to confirm
                </label>
                <input
                  id="delete-confirm"
                  type="text"
                  autoComplete="off"
                  value={confirmText}
                  onChange={(e) => setConfirmText(e.target.value)}
                  className="field w-full"
                />
              </div>
              {error && (
                <p role="alert" className="text-body text-danger">
                  {error}
                </p>
              )}
              <div className="flex gap-2 justify-end">
                <Button
                  variant="secondary"
                  onClick={() => {
                    setConfirming(false);
                    setError(null);
                    setPassword("");
                    setConfirmText("");
                  }}
                >
                  Cancel
                </Button>
                <Button
                  id="confirm-delete-account-button"
                  type="submit"
                  variant="danger"
                  disabled={busy || confirmText !== "DELETE" || (hasPassword && !password)}
                >
                  {busy ? "Deleting..." : "Permanently delete"}
                </Button>
              </div>
            </form>
          )}
        </div>
      </Card>
    </section>
  );
}
