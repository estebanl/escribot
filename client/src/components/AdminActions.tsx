import { useState } from "react";
import { useRevalidator } from "react-router";
import { Button } from "@/components/ui";

export function CompPlanToggle({ userId, compPro }: { userId: string; compPro: boolean }) {
  const { revalidate } = useRevalidator();
  const [busy, setBusy] = useState(false);

  async function toggle() {
    setBusy(true);
    const res = await fetch(`/api/admin/users/${encodeURIComponent(userId)}`, {
      method: "PATCH",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ plan: compPro ? "free" : "pro" }),
    });
    setBusy(false);
    if (res.ok) void revalidate();
    else alert("Could not change the plan.");
  }

  return (
    <Button
      size="sm"
      variant="secondary"
      onClick={toggle}
      disabled={busy}
      className="whitespace-nowrap"
    >
      {compPro ? "Remove comp Pro" : "Give comp Pro"}
    </Button>
  );
}

export function MigrateImagesButton({ count }: { count: number }) {
  const { revalidate } = useRevalidator();
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  async function run() {
    setBusy(true);
    setMessage(null);
    let moved = 0;
    let failed = 0;
    // Process in batches until nothing movable is left.
    for (let i = 0; i < 200; i++) {
      const res = await fetch("/api/admin/migrate-images", { method: "POST" });
      if (!res.ok) {
        setMessage("Migration failed. Try again.");
        break;
      }
      const data = (await res.json()) as { moved: number; failed: number; remaining: number };
      moved += data.moved;
      failed += data.failed;
      if (data.moved === 0 || data.remaining === 0) break;
    }
    setMessage(`Moved ${moved} image${moved === 1 ? "" : "s"}${failed ? `, ${failed} could not be moved` : ""}.`);
    setBusy(false);
    void revalidate();
  }

  return (
    <div className="flex items-center gap-3">
      <Button
        size="sm"
        variant="primary"
        onClick={run}
        disabled={busy || count === 0}
      >
        {busy ? "Moving..." : `Move ${count} inline image${count === 1 ? "" : "s"} to storage`}
      </Button>
      {message && <span className="text-label text-ink-secondary">{message}</span>}
    </div>
  );
}
