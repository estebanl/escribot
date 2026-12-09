/**
 * The AI allowance answers the server gives (AiAccessGuard): an allowance used up, the Free
 * daily capacity reached, or an email address not verified yet. The server sends a `code`
 * with each, and the browser turns them into a card that points to Pro, instead of plain
 * error text.
 */
export type AiLimitCode = "quota_exceeded" | "free_capacity_reached" | "verification_required";

export interface AiLimit {
  code: AiLimitCode;
  message: string;
  /** Set when this person can upgrade to Pro. */
  upgradeUrl?: string;
  /** When the monthly allowance comes back (ISO time). */
  resetsAt?: string;
}

const CODES: readonly string[] = ["quota_exceeded", "free_capacity_reached", "verification_required"];

/** The allowance answer in an error body, or null for any other error. */
export function aiLimitFrom(body: unknown): AiLimit | null {
  if (!body || typeof body !== "object") return null;
  const b = body as Record<string, unknown>;
  if (typeof b.code !== "string" || !CODES.includes(b.code) || typeof b.error !== "string") return null;
  return {
    code: b.code as AiLimitCode,
    message: b.error,
    upgradeUrl: typeof b.upgradeUrl === "string" ? b.upgradeUrl : undefined,
    resetsAt: typeof b.resetsAt === "string" ? b.resetsAt : undefined,
  };
}

/** Same, from a response body that has not been parsed yet. */
export function aiLimitFromText(raw: string): AiLimit | null {
  try {
    return aiLimitFrom(JSON.parse(raw));
  } catch {
    return null;
  }
}
