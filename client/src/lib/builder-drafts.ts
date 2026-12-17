import type { BuilderProgress, BuilderSession } from "./types";

export type LocalDraft = {
  revision: number;
  progress: BuilderProgress;
  pending?: BuilderProgress;
};

export const sameProgress = (a: BuilderProgress, b: BuilderProgress) =>
  a === b || JSON.stringify(a) === JSON.stringify(b);

export function draftKey(id: string) {
  // A clean tab or late PUT response must never erase another editor's work.
  return "escribot:builder:" + id + ":" + crypto.randomUUID();
}

export function readDrafts(session: BuilderSession) {
  const prefix = "escribot:builder:" + session.id;
  const drafts = [];
  try {
    for (const key of Object.keys(localStorage)) {
      // Also recognize the original single-draft key.
      if (key !== prefix && !key.startsWith(prefix + ":")) continue;
      const raw = localStorage.getItem(key);
      if (!raw) continue;
      try {
        const { revision, progress, pending }: LocalDraft = JSON.parse(raw);
        if (
          !progress?.paragraphs?.[progress.index] ||
          sameProgress(progress, session.progress)
        )
          continue;
        const matches =
          revision === session.revision ||
          (revision + 1 === session.revision &&
            !!pending &&
            sameProgress(pending, session.progress));
        drafts.push({ key, raw, progress, matches });
      } catch {
        // A corrupt entry should not hide other copies.
      }
    }
  } catch {
    // Storage may be blocked. The first failed write enables server autosave.
  }
  return drafts;
}

export type DraftCopy = ReturnType<typeof readDrafts>[number];

export function discardCopy(copy: DraftCopy) {
  try {
    if (localStorage.getItem(copy.key) === copy.raw)
      localStorage.removeItem(copy.key);
  } catch {
    // Leave the recovery copy intact if storage is unavailable.
  }
}

export function writeDraft(key: string, draft: LocalDraft | null) {
  try {
    if (draft) localStorage.setItem(key, JSON.stringify(draft));
    else localStorage.removeItem(key);
    return true;
  } catch {
    return false;
  }
}
