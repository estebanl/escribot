import type { ComponentPropsWithoutRef, ReactNode } from "react";
import { ChevronDown } from "lucide-react";
import { cn } from "./cn";

/**
 * The arrow on everything that expands and collapses: down while closed, up
 * while open. Without `open` it follows the `CollapseDetails` around it.
 */
export function CollapseArrow({ open, className }: { open?: boolean; className?: string }) {
  return (
    <ChevronDown
      aria-hidden="true"
      className={cn(
        "w-4 h-4 shrink-0 transition-transform duration-200 motion-reduce:transition-none",
        open === undefined ? "group-open/collapse:rotate-180" : open && "rotate-180",
        className
      )}
    />
  );
}

export interface CollapseToggleProps {
  open: boolean;
  onToggle: () => void;
  /** what the section holds; stays the same open or closed, the arrow shows the state */
  children: ReactNode;
  icon?: ReactNode;
  className?: string;
}

/** Text control for a section that has no card header of its own. */
export function CollapseToggle({ open, onToggle, children, icon, className }: CollapseToggleProps) {
  return (
    <button
      type="button"
      aria-expanded={open}
      onClick={onToggle}
      className={cn(
        "inline-flex items-center gap-1.5 rounded-xs text-label font-medium text-accent hover:underline cursor-pointer focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent",
        className
      )}
    >
      {icon}
      <span>{children}</span>
      <CollapseArrow open={open} />
    </button>
  );
}

export interface CollapseDetailsProps extends ComponentPropsWithoutRef<"details"> {
  summary: ReactNode;
  summaryClassName?: string;
}

/** Native `<details>` with the standard arrow in place of the browser's triangle. */
export function CollapseDetails({
  summary,
  summaryClassName = "justify-between",
  className,
  children,
  ...rest
}: CollapseDetailsProps) {
  return (
    <details className={cn("group/collapse", className)} {...rest}>
      <summary
        className={cn(
          "flex items-center gap-1.5 list-none [&::-webkit-details-marker]:hidden rounded-xs cursor-pointer focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent",
          summaryClassName
        )}
      >
        {summary}
        <CollapseArrow />
      </summary>
      {children}
    </details>
  );
}
