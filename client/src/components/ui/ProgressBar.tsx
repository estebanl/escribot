import { cn } from "./cn";

export type ProgressTone = "accent" | "warm" | "danger" | "success";

const FILL: Record<ProgressTone, string> = {
  accent: "bg-accent",
  warm: "bg-warm",
  danger: "bg-danger",
  success: "bg-success",
};

export interface ProgressBarProps {
  value: number;
  max?: number;
  tone?: ProgressTone;
  label?: string;
  className?: string;
}

export function ProgressBar({
  value,
  max = 100,
  tone = "accent",
  label,
  className,
}: ProgressBarProps) {
  const safeMax = max > 0 ? max : 100;
  const pct = Math.min(100, Math.max(0, (value / safeMax) * 100));

  return (
    <div
      role="progressbar"
      aria-label={label}
      aria-valuenow={Math.round(value)}
      aria-valuemin={0}
      aria-valuemax={safeMax}
      className={cn("h-1.5 w-full rounded-full bg-subtle overflow-hidden", className)}
    >
      <div
        className={cn("h-full rounded-full transition-[width] duration-200", FILL[tone])}
        style={{ width: `${pct}%` }}
      />
    </div>
  );
}
