import { useEffect, useId, useRef, type ReactNode } from "react";
import { X } from "lucide-react";
import { cn } from "./cn";

export type DialogSize = "sm" | "md" | "lg" | "xl";

const SIZES: Record<DialogSize, string> = {
  sm: "max-w-sm",
  md: "max-w-lg",
  lg: "max-w-2xl",
  xl: "max-w-3xl",
};

export interface DialogProps {
  open: boolean;
  onClose: () => void;
  title?: ReactNode;
  description?: ReactNode;
  size?: DialogSize;
  dismissible?: boolean;
  showCloseButton?: boolean;
  footer?: ReactNode;
  className?: string;
  bodyClassName?: string;
  ariaLabel?: string;
  children: ReactNode;
}

export function Dialog({
  open,
  onClose,
  title,
  description,
  size = "md",
  dismissible = true,
  showCloseButton = true,
  footer,
  className,
  bodyClassName,
  ariaLabel,
  children,
}: DialogProps) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const descriptionId = useId();

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;

    if (open) {
      if (!dialog.open) {
        dialog.showModal();
      }
    } else if (dialog.open) {
      dialog.close();
    }
  }, [open]);

  if (!open) return null;

  return (
    <dialog
      ref={ref}
      aria-labelledby={title ? titleId : undefined}
      aria-describedby={description ? descriptionId : undefined}
      aria-label={!title ? ariaLabel : undefined}
      className={cn("ds-dialog w-[calc(100vw-2rem)]", SIZES[size])}
      onCancel={(e) => {
        e.preventDefault();
        if (dismissible) onClose();
      }}
      onClick={(e) => {
        if (dismissible && e.target === ref.current) {
          onClose();
        }
      }}
    >
      <div
        className={cn(
          "bg-elevated border border-line rounded-2xl shadow-float flex flex-col max-h-[calc(100dvh-2rem)] overflow-hidden text-ink",
          className,
        )}
      >
        {(title || showCloseButton) && (
          <div className="flex items-start justify-between gap-4 px-6 pt-5 pb-4 border-b border-line shrink-0">
            <div className="min-w-0 space-y-1">
              {title && (
                <h2 id={titleId} className="font-serif text-heading font-semibold text-ink">
                  {title}
                </h2>
              )}
              {description && (
                <p id={descriptionId} className="text-label text-ink-secondary">
                  {description}
                </p>
              )}
            </div>
            {showCloseButton && dismissible && (
              <button
                type="button"
                onClick={onClose}
                aria-label="Close dialog"
                className="shrink-0 -mr-1 -mt-1 p-1.5 rounded-lg text-ink-muted hover:text-ink hover:bg-subtle transition cursor-pointer focus-visible:outline-2 focus-visible:outline-accent focus-visible:outline-offset-2"
              >
                <X className="w-5 h-5" />
              </button>
            )}
          </div>
        )}

        <div className={cn("overflow-y-auto px-6 py-5", bodyClassName)}>{children}</div>

        {footer && (
          <div className="flex flex-wrap items-center justify-end gap-2 px-6 py-4 border-t border-line bg-subtle/40 shrink-0">
            {footer}
          </div>
        )}
      </div>
    </dialog>
  );
}
