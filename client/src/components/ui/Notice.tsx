import type { HTMLAttributes, ReactNode } from "react";
import { X } from "lucide-react";
import { cn } from "./cn";

export type NoticeTone = "info" | "accent" | "warm" | "success" | "danger";

const TONES: Record<NoticeTone, string> = {
  info: "bg-subtle border-line-strong text-ink-secondary",
  accent: "bg-accent-soft border-accent/25 text-ink",
  warm: "bg-warm-soft border-warm/30 text-ink",
  success: "bg-success-soft border-success/30 text-success",
  danger: "bg-danger-soft border-danger/30 text-danger",
};

export interface NoticeProps extends Omit<HTMLAttributes<HTMLDivElement>, "title"> {
  tone?: NoticeTone;
  title?: ReactNode;
  icon?: ReactNode;
  actions?: ReactNode;
  onDismiss?: () => void;
  dismissLabel?: string;
}

export function Notice({
  tone = "info",
  title,
  icon,
  actions,
  onDismiss,
  dismissLabel = "Dismiss",
  className,
  children,
  role,
  ...rest
}: NoticeProps) {
  const computedRole = role ?? (tone === "danger" ? "alert" : "status");

  return (
    <div
      role={computedRole}
      className={cn(
        "rounded-xl border p-3.5 text-label flex items-start justify-between gap-3",
        TONES[tone],
        className,
      )}
      {...rest}
    >
      <div className="flex items-start gap-2.5 min-w-0 flex-1">
        {icon && <span className="shrink-0 mt-0.5">{icon}</span>}
        <div className="min-w-0 flex-1 space-y-1">
          {title && <p className="font-medium text-ink">{title}</p>}
          <div className="leading-relaxed">{children}</div>
          {actions && <div className="pt-2 flex flex-wrap items-center gap-2">{actions}</div>}
        </div>
      </div>
      {onDismiss && (
        <button
          type="button"
          onClick={onDismiss}
          aria-label={dismissLabel}
          className="shrink-0 p-1 rounded-md opacity-75 hover:opacity-100 hover:bg-surface/40 transition cursor-pointer focus-visible:outline-2 focus-visible:outline-accent focus-visible:outline-offset-2"
        >
          <X className="w-4 h-4" />
        </button>
      )}
    </div>
  );
}
