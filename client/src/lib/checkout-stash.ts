/**
 * Unsaved work kept across a trip to Stripe Checkout. Upgrading from a limit card leaves
 * the page and comes back with a full page load, so a component that holds work only in
 * React state stashes it here first (this tab's sessionStorage) and picks it up on return.
 */
const PREFIX = "escribot:checkout-stash:";

export function stashForCheckout(key: string, value: unknown): void {
  try {
    window.sessionStorage.setItem(PREFIX + key, JSON.stringify(value));
  } catch {
    /* storage blocked or full: the upgrade still goes ahead */
  }
}

/** The stashed value, or null. Read-only, so it is safe in a state initializer. */
export function peekCheckoutStash<T>(key: string): T | null {
  try {
    const raw = window.sessionStorage.getItem(PREFIX + key);
    return raw ? (JSON.parse(raw) as T) : null;
  } catch {
    return null;
  }
}

/** Forgets the stash once it has been restored, so a later visit starts fresh. */
export function clearCheckoutStash(key: string): void {
  try {
    window.sessionStorage.removeItem(PREFIX + key);
  } catch {
    /* ignore */
  }
}
