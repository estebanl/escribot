import type { ReactNode } from "react";
import { cn } from "./cn";

export interface SectionHeaderProps {
  eyebrow?: ReactNode;
  title: ReactNode;
  description?: ReactNode;
  action?: ReactNode;
  as?: "h1" | "h2" | "h3";
  className?: string;
}

export function SectionHeader({
  eyebrow,
  title,
  description,
  action,
  as: Heading = "h2",
  className,
}: SectionHeaderProps) {
  const titleClass =
    Heading === "h1"
      ? "font-serif text-title text-ink"
      : Heading === "h2"
        ? "font-serif text-heading font-semibold text-ink"
        : "text-body font-semibold text-ink";

  return (
    <div className={cn("flex flex-wrap items-end justify-between gap-3", className)}>
      <div className="space-y-1 min-w-0">
        {eyebrow && (
          <p className="text-caption uppercase tracking-wider font-semibold text-ink-muted">
            {eyebrow}
          </p>
        )}
        <Heading className={titleClass}>{title}</Heading>
        {description && <p className="text-label text-ink-secondary">{description}</p>}
      </div>
      {action && <div className="shrink-0 flex items-center gap-2">{action}</div>}
    </div>
  );
}
