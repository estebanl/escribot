import type { HTMLAttributes } from "react";
import { cn } from "./cn";

export type BadgeTone = "neutral" | "accent" | "warm" | "success" | "danger";
export type BadgeSize = "sm" | "md";

const TONES: Record<BadgeTone, string> = {
  neutral: "bg-subtle text-ink-secondary border-line",
  accent: "bg-accent-soft text-accent border-accent/25",
  warm: "bg-warm-soft text-warm border-warm/25",
  success: "bg-success-soft text-success border-success/25",
  danger: "bg-danger-soft text-danger border-danger/25",
};

const SIZES: Record<BadgeSize, string> = {
  sm: "px-2 py-0.5 text-caption",
  md: "px-2.5 py-0.5 text-label",
};

export interface BadgeProps extends HTMLAttributes<HTMLSpanElement> {
  tone?: BadgeTone;
  size?: BadgeSize;
}

export function Badge({ tone = "neutral", size = "sm", className, ...rest }: BadgeProps) {
  return (
    <span
      className={cn(
        "inline-flex items-center gap-1 rounded-full border font-medium whitespace-nowrap",
        TONES[tone],
        SIZES[size],
        className,
      )}
      {...rest}
    />
  );
}
