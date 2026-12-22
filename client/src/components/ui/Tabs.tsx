import type { ReactNode } from "react";
import { cn } from "./cn";

export interface TabItem<T extends string> {
  value: T;
  label: ReactNode;
  id?: string;
  count?: number;
}

export interface TabsProps<T extends string> {
  items: ReadonlyArray<TabItem<T>>;
  value: T;
  onChange: (value: T) => void;
  ariaLabel?: string;
  className?: string;
}

export function Tabs<T extends string>({
  items,
  value,
  onChange,
  ariaLabel,
  className,
}: TabsProps<T>) {
  const handleKeyDown = (e: React.KeyboardEvent<HTMLButtonElement>, index: number) => {
    let next: number;
    if (e.key === "ArrowRight") next = (index + 1) % items.length;
    else if (e.key === "ArrowLeft") next = (index - 1 + items.length) % items.length;
    else if (e.key === "Home") next = 0;
    else if (e.key === "End") next = items.length - 1;
    else return;

    e.preventDefault();
    // Focus follows the selection, so the next arrow press starts from the new tab.
    (e.currentTarget.parentElement?.children[next] as HTMLElement | undefined)?.focus();
    onChange(items[next].value);
  };

  return (
    <div
      role="tablist"
      aria-label={ariaLabel}
      className={cn("inline-flex p-1 rounded-xl bg-subtle max-w-full overflow-x-auto", className)}
    >
      {items.map((item, idx) => {
        const active = item.value === value;
        return (
          <button
            key={item.value}
            id={item.id}
            type="button"
            role="tab"
            aria-selected={active}
            tabIndex={active ? 0 : -1}
            onClick={() => onChange(item.value)}
            onKeyDown={(e) => handleKeyDown(e, idx)}
            className={cn(
              "px-3.5 py-1.5 rounded-lg text-label font-medium whitespace-nowrap transition cursor-pointer focus-visible:outline-2 focus-visible:outline-accent focus-visible:outline-offset-2",
              active
                ? "bg-surface text-ink shadow-card"
                : "text-ink-secondary hover:text-ink",
            )}
          >
            {item.label}
            {typeof item.count === "number" && (
              <span className="ml-1.5 text-caption text-ink-muted tabular-nums">
                {item.count}
              </span>
            )}
          </button>
        );
      })}
    </div>
  );
}
