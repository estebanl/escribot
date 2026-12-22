import type { ReactNode } from "react";
import { Card } from "./Card";
import { cn } from "./cn";

export interface EmptyStateProps {
  icon?: ReactNode;
  title: ReactNode;
  description?: ReactNode;
  action?: ReactNode;
  className?: string;
}

export function EmptyState({ icon, title, description, action, className }: EmptyStateProps) {
  return (
    <Card padding="lg" className={cn("text-center space-y-3", className)}>
      {icon && (
        <div className="mx-auto flex h-11 w-11 items-center justify-center rounded-xl bg-subtle text-ink-secondary">
          {icon}
        </div>
      )}
      <div className="space-y-1">
        <h3 className="font-serif text-heading font-semibold text-ink">{title}</h3>
        {description && (
          <p className="text-body text-ink-secondary max-w-md mx-auto">{description}</p>
        )}
      </div>
      {action && <div className="pt-2 flex justify-center gap-2">{action}</div>}
    </Card>
  );
}
