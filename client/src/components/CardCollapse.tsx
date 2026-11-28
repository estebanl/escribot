import { useCallback, useState } from "react";
import { ChevronDown } from "lucide-react";

const STORAGE_PREFIX = "escribot:coach-card:";

function readStored(cardId: string): boolean | null {
  try {
    const raw = window.localStorage.getItem(STORAGE_PREFIX + cardId);
    if (raw === "open") return true;
    if (raw === "closed") return false;
  } catch {
    /* storage blocked (private mode etc.): fall back to the default */
  }
  return null;
}

/**
 * Open/closed state for a collapsible card. The student's last choice for
 * each card is remembered on this device; until they make one, the card
 * uses `defaultOpen`.
 */
export function useCardCollapse(cardId: string, defaultOpen = true) {
  const [open, setOpenState] = useState(() => readStored(cardId) ?? defaultOpen);

  const setOpen = useCallback(
    (next: boolean) => {
      setOpenState(next);
      try {
        window.localStorage.setItem(STORAGE_PREFIX + cardId, next ? "open" : "closed");
      } catch {
        /* not persisted; the toggle still works for this visit */
      }
    },
    [cardId]
  );

  const toggle = useCallback(() => setOpen(!open), [open, setOpen]);

  return { open, setOpen, toggle, bodyId: `coach-card-${cardId}-body` };
}

/** The one collapse/expand control every coach card uses, placed at the right of its header. */
export function CardToggle({
  open,
  onToggle,
  controls,
  label,
}: {
  open: boolean;
  onToggle: () => void;
  /** id of the card body this button shows and hides */
  controls: string;
  /** the card's name, read out by screen readers ("Collapse Suggested Keywords") */
  label: string;
}) {
  const action = open ? "Collapse" : "Expand";
  return (
    <button
      type="button"
      onClick={onToggle}
      aria-expanded={open}
      aria-controls={controls}
      aria-label={`${action} ${label}`}
      title={action}
      className="shrink-0 -my-1 -mr-1.5 inline-flex items-center justify-center w-8 h-8 rounded-lg text-ink-muted hover:text-ink hover:bg-subtle transition cursor-pointer focus-visible:outline-2 focus-visible:outline-accent"
    >
      <ChevronDown
        aria-hidden="true"
        className={`w-4 h-4 transition-transform duration-200 motion-reduce:transition-none ${
          open ? "rotate-180" : ""
        }`}
      />
    </button>
  );
}
