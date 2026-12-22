import { CRITERION_TOKENS, type CriterionKey } from "@/lib/theme-tokens";
import { cn } from "./cn";

export interface CriterionBadgeProps {
  criterion: CriterionKey;
  showFullLabel?: boolean;
  size?: "sm" | "md";
  className?: string;
}

export function CriterionBadge({
  criterion,
  showFullLabel = false,
  size = "sm",
  className,
}: CriterionBadgeProps) {
  const meta = CRITERION_TOKENS[criterion];
  return (
    <span
      className={cn(
        "inline-flex items-center rounded-full border font-semibold whitespace-nowrap",
        size === "sm" ? "px-2 py-0.5 text-caption" : "px-2.5 py-0.5 text-label",
        meta.badgeClass,
        className,
      )}
    >
      {showFullLabel ? meta.label : meta.code}
    </span>
  );
}

export interface BandScoreProps {
  score: number;
  target?: number | null;
  label?: string;
  size?: "sm" | "md" | "lg";
  className?: string;
}

export function BandScore({
  score,
  target,
  label,
  size = "md",
  className,
}: BandScoreProps) {
  const reached = typeof target === "number" && score >= target;
  const sizeClass =
    size === "sm"
      ? "text-label font-semibold px-2 py-0.5 rounded-md"
      : size === "lg"
        ? "text-title font-bold px-3.5 py-1.5 rounded-xl"
        : "text-heading font-bold px-2.5 py-1 rounded-lg";

  return (
    <span
      className={cn(
        "inline-flex items-baseline gap-1.5 font-mono tabular-nums border",
        reached
          ? "bg-success-soft text-success border-success/25"
          : "bg-accent-soft text-accent border-accent/25",
        sizeClass,
        className,
      )}
    >
      {label && <span className="font-sans text-caption font-medium opacity-80">{label}</span>}
      <span>{score.toFixed(1)}</span>
    </span>
  );
}
