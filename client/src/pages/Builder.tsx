import { useCallback, useEffect, useRef, useState } from "react";
import { Link, useBlocker, useLoaderData, useNavigate } from "react-router";
import {
  readDrafts,
  discardCopy,
  draftKey,
  sameProgress,
  writeDraft,
  type DraftCopy,
} from "@/lib/builder-drafts";
import { Sparkles } from "lucide-react";
import { AppShell } from "@/components/AppShell";
import { TaskVisualRenderer } from "@/components/TaskVisualRenderer";
import { AiLimitNotice } from "@/components/AiLimitNotice";
import { CardToggle, useCardCollapse } from "@/components/CardCollapse";
import { GrowingTextarea } from "@/components/GrowingTextarea";
import {
  buttonVariants,
  cardClasses,
  CollapseArrow,
  CollapseDetails,
} from "@/components/ui";
import { loadJson, requireUser } from "@/lib/api";
import { aiLimitFrom, type AiLimit } from "@/lib/ai-limit";
import { submitEvaluationStream } from "@/lib/client-evaluate";
import {
  countEssayWords,
  getMinimumWords,
  levelFromBand,
} from "@/lib/ielts-utils";
import type {
  BuilderHome,
  BuilderSession,
  BuilderProgress,
  BuilderAdvice,
  TaskType,
} from "@/lib/types";

const root = "/api/builder/sessions";
const card = cardClasses({
  padding: "none",
  className: "p-5 sm:p-6 space-y-4 min-w-0",
});
const button = buttonVariants({ variant: "secondary" });
const primary = buttonVariants({ variant: "primary" });
const row = "flex items-center gap-2 flex-wrap";
const label = "text-label font-bold tracking-widest uppercase text-accent";
const uploadsShown = 3;
const unavailable =
  "AI is unavailable. You can still write, save and finish a curated essay.";

export async function loader({
  request,
  params,
}: {
  request: Request;
  params: { id?: string };
}) {
  const [user, home, session] = await Promise.all([
    requireUser(request),
    loadJson<BuilderHome>("/api/pages/builder", request),
    params.id
      ? loadJson<BuilderSession>(
          root + "/" + encodeURIComponent(params.id),
          request,
        )
      : null,
  ]);
  return { user, home, session };
}
export function Page() {
  const { user, home, session } = useLoaderData<typeof loader>();
  return (
    <AppShell user={user}>
      <div
        className={
          (session ? "max-w-7xl" : "max-w-6xl") +
          " mx-auto px-4 py-8 space-y-6"
        }
      >
        {session ? (
          <RecoverWorkspace key={session.id} initial={session} home={home} />
        ) : (
          <Catalog home={home} />
        )}
      </div>
    </AppShell>
  );
}
async function send<T>(
  url: string,
  body: unknown,
  method = "POST",
): Promise<T> {
  const response = await fetch(url, {
    method,
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
  const result = await response.json().catch(() => null);
  if (!response.ok) throw result ?? new Error("Request failed. Try again.");
  return result;
}
function useAction() {
  const [busy, setBusy] = useState("");
  const [error, setError] = useState("");
  const [limit, setLimit] = useState<AiLimit | null>(null);
  async function run(message: string, work: () => Promise<void>) {
    setBusy(message);
    setError("");
    setLimit(null);
    try {
      await work();
    } catch (e) {
      const issue = aiLimitFrom(e);
      if (issue) setLimit(issue);
      else
        setError(
          e instanceof Error
            ? e.message
            : ((e as { error?: string })?.error ?? "Please try again."),
        );
    } finally {
      setBusy("");
    }
  }
  return {
    run,
    busy,
    setBusy,
    notice: (
      <div aria-live="polite">
        {busy && <p>{busy}</p>}
        {error && <p role="alert">{error}</p>}
        {limit && <AiLimitNotice limit={limit} />}
      </div>
    ),
  };
}
function Catalog({ home }: { home: BuilderHome }) {
  const [level, setLevel] = useState(levelFromBand(home.currentBand));
  const [task, setTask] = useState<TaskType>("task2");
  const [sessions, setSessions] = useState(home.sessions);
  const [allUploads, setAllUploads] = useState(false);
  const navigate = useNavigate();
  const { busy, run, notice } = useAction();
  const start = (templateId?: string) =>
    run(templateId ? "Opening…" : "Creating your topic…", async () => {
      const b = await send<BuilderSession>(
        templateId ? root : "/api/builder/generate",
        { level, templateId, taskType: task },
      );
      navigate("/builder/" + b.id);
    });
  return (
    <>
      <header className="space-y-2">
        <p className={label}>Guided writing</p>
        <h1 className="text-title font-semibold">Essay Builder</h1>
        <p>Craft sentences, weave paragraphs and bring your essay together.</p>
      </header>
      <div className="grid lg:grid-cols-[2fr_1fr] gap-6">
        <section className="space-y-4 min-w-0">
          <div className={row}>
            {(["beginner", "intermediate", "advanced"] as const).map((l) => (
              <button
                key={l}
                aria-pressed={level === l}
                className={(level === l ? primary : button) + " capitalize"}
                onClick={() => setLevel(l)}
              >
                {l}
              </button>
            ))}
          </div>
          <div className={row}>
            {(["task1", "task2"] as const).map((t) => (
              <button
                key={t}
                className={task === t ? primary : button}
                aria-pressed={task === t}
                onClick={() => setTask(t)}
              >
                Task {t.at(-1)}
              </button>
            ))}
          </div>
          <div className="space-y-2">
            <p className="flex flex-wrap items-center gap-x-3 gap-y-1 text-body text-ink-muted">
              <button
                className="inline-flex items-center gap-1.5 font-semibold text-accent hover:underline underline-offset-4 cursor-pointer disabled:opacity-50 disabled:cursor-default disabled:no-underline"
                disabled={!!busy || home.keySource === "none"}
                onClick={() => start()}
              >
                <Sparkles className="size-4" aria-hidden />
                Generate a fresh topic with AI
              </button>
              {home.keySource === "none"
                ? unavailable
                : home.keySource === "platform" &&
                  "Uses one guided essay (" +
                    home.builderEssays.used +
                    " of " +
                    (home.builderEssays.limit ?? "unlimited") +
                    " used this month)."}
            </p>
            {notice}
          </div>
          {[true, false].map((mine) => {
            const topics = home.templates.filter(
              (t) => t.taskType === task && t.mine === mine,
            );
            // Uploads come newest first; a long library shows the newest few.
            const shown =
              mine && !allUploads ? topics.slice(0, uploadsShown) : topics;
            return (
              <div key={String(mine)} className="space-y-4">
                <h2 className="font-semibold text-heading">
                  {mine ? "Your uploaded tasks" : "Practice topics"}
                </h2>
                {mine && topics.length === 0 && (
                  <p className="text-ink-muted text-body">
                    Tasks you upload in the{" "}
                    <Link className="underline" to="/">
                      Studio
                    </Link>{" "}
                    show up here.
                  </p>
                )}
                {shown.map((t) => (
                  <article key={t.id} className={card}>
                    <p className={label}>{t.category.replaceAll("_", " ")}</p>
                    <h3 className="text-heading font-semibold">{t.title}</h3>
                    <p className="line-clamp-3">
                      {t.promptText.split("\n")[0]}
                    </p>
                    <button
                      disabled={!!busy}
                      className={button}
                      onClick={() => start(t.id)}
                    >
                      Start writing →
                    </button>
                  </article>
                ))}
                {mine && topics.length > uploadsShown && (
                  <button
                    className={button}
                    aria-expanded={allUploads}
                    onClick={() => setAllUploads(!allUploads)}
                  >
                    {allUploads
                      ? "Show fewer"
                      : "Show all " + topics.length + " uploaded tasks"}
                    <CollapseArrow open={allUploads} />
                  </button>
                )}
              </div>
            );
          })}
        </section>
        <aside className="space-y-5 min-w-0">
          {[false, true].map((done) => (
            <section className={card} key={String(done)}>
              <h2 className="font-semibold text-heading">
                {done ? "Completed" : "In progress"}
              </h2>
              {!sessions.some((s) => !!s.completedAt === done) && (
                <p className="text-ink-muted text-body">No essays here yet.</p>
              )}
              {sessions
                .filter((s) => !!s.completedAt === done)
                .map((s) => (
                  <div key={s.id} className="border-t border-line pt-3">
                    <Link
                      className="font-semibold hover:underline"
                      to={"/builder/" + s.id}
                    >
                      {s.title}
                    </Link>
                    <p className="text-body capitalize">
                      {s.level} · {s.paragraphs}/4 paragraphs
                    </p>
                    <button
                      className="text-label underline cursor-pointer"
                      disabled={!!busy}
                      onClick={() => {
                        if (confirm("Delete this Builder essay?"))
                          void run("Deleting…", async () => {
                            await send(root + "/" + s.id, undefined, "DELETE");
                            setSessions(sessions.filter((x) => x.id !== s.id));
                          });
                      }}
                    >
                      Delete
                    </button>
                  </div>
                ))}
            </section>
          ))}
        </aside>
      </div>
    </>
  );
}
function Feedback({ advice }: { advice: BuilderAdvice }) {
  const [saved, setSaved] = useState(false);
  const { run, busy, notice } = useAction();
  return (
    <div className="rounded-xl bg-accent-soft p-4 text-label space-y-2">
      <p>
        <strong>Working well</strong> {advice.strength}
      </p>
      <p>
        <strong>Improve</strong> {advice.issue}
      </p>
      <p>
        <strong>Coach suggestion</strong> {advice.suggestion}
      </p>
      {advice.vaultCandidate && (
        <>
          <p>
            {advice.vaultCandidate.originalText} →{" "}
            {advice.vaultCandidate.upgradedText}
          </p>
          <button
            className={button}
            disabled={saved || !!busy}
            onClick={() =>
              run("Saving…", async () => {
                await send("/api/vault", advice.vaultCandidate);
                setSaved(true);
              })
            }
          >
            {saved ? "Saved" : "Save to Vault"}
          </button>
        </>
      )}
      {notice}
    </div>
  );
}

// Debounce local saves, falling back to the server when storage is unavailable.
const LOCAL_SAVE_MS = 500;

function preview(p: BuilderProgress) {
  return [...p.paragraphs.flatMap((w) => [...w.sentences, w.text]), p.essay]
    .filter(Boolean)
    .join("\n\n");
}

function RecoverWorkspace({
  initial,
  home,
}: {
  initial: BuilderSession;
  home: BuilderHome;
}) {
  const [copies] = useState(() => readDrafts(initial));
  const [choice, choose] = useState<DraftCopy | null | undefined>(() =>
    !copies.length
      ? null
      : copies.length === 1 && copies[0].matches
        ? copies[0]
        : undefined,
  );
  if (choice !== undefined)
    return <Workspace initial={initial} home={home} restored={choice} />;
  return (
    <section className={card}>
      <h1 className="text-title font-semibold">
        Choose a draft for {initial.topic.title}
      </h1>
      <p>
        We found different versions of your writing. Review them before
        continuing. Keeping the server version discards the local copies shown
        here.
      </p>
      <CollapseDetails summary="Server version" summaryClassName="">
        <p className="whitespace-pre-wrap">{preview(initial.progress)}</p>
      </CollapseDetails>
      <button
        className={button}
        onClick={() => {
          copies.forEach(discardCopy);
          choose(null);
        }}
      >
        Keep server version
      </button>
      {copies.map((copy, i) => (
        <div key={copy.key} className="space-y-2">
          <CollapseDetails
            open
            summary={"Local draft " + (i + 1)}
            summaryClassName=""
          >
            <p className="whitespace-pre-wrap">{preview(copy.progress)}</p>
          </CollapseDetails>
          <button className={primary} onClick={() => choose(copy)}>
            Restore local draft
          </button>
        </div>
      ))}
    </section>
  );
}

function useDraft(initial: BuilderSession, restored: DraftCopy | null) {
  const [key] = useState(() => draftKey(initial.id));
  const [session, setSession] = useState(initial);
  const [progress, setProgress] = useState(
    restored?.progress ?? initial.progress,
  );
  const latest = useRef(progress);
  const stored = useRef(initial);
  const pending = useRef<BuilderProgress | undefined>(undefined);
  const source = useRef(restored);
  const edited = useRef(false);
  const queue = useRef(Promise.resolve());
  const [saveError, setSaveError] = useState("");
  const [dirty, setDirty] = useState(!!restored);

  const saveLocal = useCallback(() => {
    const synced =
      !pending.current && sameProgress(latest.current, stored.current.progress);
    const ok = writeDraft(
      key,
      synced
        ? null
        : {
            revision: stored.current.revision,
            progress: latest.current,
            pending: pending.current,
          },
    );
    if ((ok || synced) && source.current) {
      discardCopy(source.current);
      source.current = null;
    }
    return ok || synced;
  }, [key]);

  const flush = useCallback(() => {
    const save = queue.current.then(async () => {
      const next = latest.current;
      if (next === stored.current.progress) return;
      if (pending.current || !sameProgress(next, stored.current.progress)) {
        pending.current = next;
        saveLocal();
        const saved = await send<BuilderSession>(
          root + "/" + initial.id,
          { progress: next, revision: stored.current.revision },
          "PUT",
        );
        pending.current = undefined;
        setSession(saved);
        stored.current = { ...saved, progress: next };
      } else stored.current = { ...stored.current, progress: next };
      saveLocal();
      setSaveError("");
      if (next === latest.current) setDirty(false);
    });
    queue.current = save.catch((error) => {
      const local = saveLocal();
      setSaveError(
        (error?.error ?? "Not synced. Check your connection and retry.") +
          (local
            ? " Your writing is kept on this device."
            : " Changes are unsaved. Stay on this page."),
      );
    });
    return save;
  }, [initial.id, saveLocal]);

  function edit(p: BuilderProgress) {
    const prev = latest.current;
    edited.current = true;
    latest.current = p;
    setProgress(p);
    setDirty(true);
    if (p.stage !== prev.stage || p.index !== prev.index) {
      void flush().catch(() => {});
    }
  }

  useEffect(() => {
    if (!dirty || !edited.current) return;
    const timer = setTimeout(() => {
      if (!saveLocal()) void flush().catch(() => {});
    }, LOCAL_SAVE_MS);
    return () => clearTimeout(timer);
  }, [dirty, progress, saveLocal, flush]);

  const blocker = useBlocker(
    useCallback(() => {
      if (!dirty) return false;
      // Also sync a recovered draft when leaving without further edits.
      edited.current = true;
      return !saveLocal();
    }, [dirty, saveLocal]),
  );
  useEffect(() => {
    if (blocker.state === "blocked" && !dirty) blocker.proceed();
  }, [blocker, dirty]);
  useEffect(() => {
    function warn(e: BeforeUnloadEvent) {
      if (dirty && edited.current && !saveLocal()) e.preventDefault();
    }
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty, saveLocal]);

  useEffect(() => {
    function persist() {
      if (edited.current) saveLocal();
    }
    window.addEventListener("pagehide", persist);
    return () => {
      window.removeEventListener("pagehide", persist);
      if (edited.current) {
        saveLocal();
        void flush().catch(() => {});
      }
    };
  }, [saveLocal, flush]);
  return {
    session,
    progress,
    edit,
    saveError,
    dirty,
    blocker,
    flush,
    stored,
    setSession,
  };
}
function Workspace({
  restored,
  initial,
  home,
}: {
  restored: DraftCopy | null;
  initial: BuilderSession;
  home: BuilderHome;
}) {
  const {
    session: b,
    progress: p,
    edit,
    saveError,
    dirty,
    blocker,
    flush,
    stored,
    setSession,
  } = useDraft(initial, restored);
  const { busy, setBusy, run, notice } = useAction();
  const [retrying, setRetrying] = useState(false);
  const prompt = useCardCollapse("builder-prompt");
  const navigate = useNavigate();
  const { topic } = b;
  const i = p.index,
    w = p.paragraphs[i],
    plan = topic.blueprint[i];
  const final = p.stage === "essay",
    batch = p.stage === "sentences";
  const filled = w.sentences.every((s) => s.trim());
  const texts = p.paragraphs.map((x) => x.text);
  const allWoven = p.paragraphs.every(
    (x) =>
      x.text.trim() &&
      x.sentences.every((s) => s.trim()) &&
      same(x.sentences, x.wovenFrom),
  );
  const stale = final
    ? !same(texts, p.assembledFrom)
    : !batch && !same(w.sentences, w.wovenFrom);
  const ai = home.keySource !== "none" && !b.imported;
  const key = final ? "essay" : p.stage + "-" + i;
  const check = b.checks[key];
  const cards = dirty ? [] : (check?.cards ?? []);
  const left = (final ? 1 : batch ? 3 : 2) - (check?.count ?? 0);
  const ready =
    !stale && (batch ? filled : final ? p.essay.trim() : w.text.trim());
  function same(a: string[], previous?: string[]) {
    return a.every((s, n) => s === previous?.[n]);
  }
  function paragraph(change: Partial<typeof w>, stage = p.stage) {
    edit({
      ...p,
      stage,
      paragraphs: p.paragraphs.map((x, n) =>
        n === i ? { ...x, ...change } : x,
      ),
    });
  }
  function sentence(n: number, value: string) {
    paragraph({
      sentences: w.sentences.map((s, k) => (n === k ? value.slice(0, 950) : s)),
    });
  }
  function assemble() {
    edit({
      ...p,
      stage: "essay",
      ...(p.assembledFrom
        ? {}
        : { essay: texts.join("\n\n"), assembledFrom: texts }),
    });
  }
  function act(action: string) {
    void run(action === "complete" ? "Finishing…" : "Reviewing…", async () => {
      await flush();
      const url = root + "/" + b.id + "/" + action;
      const body = { revision: stored.current.revision };
      if (action === "promote-to-exam") {
        const { sessionId, promptId, graded } = await send<{
          sessionId: string;
          promptId: string;
          graded: boolean;
        }>(url, body);
        if (!graded) {
          const result = await submitEvaluationStream(
            {
              sessionId,
              submissions: [
                { promptId, taskType: topic.taskType, essayText: p.essay },
              ],
            },
            setBusy,
          );
          if (!result.ok)
            throw result.limit
              ? { ...result.limit, error: result.limit.message }
              : new Error(result.error);
        }
        navigate("/session/" + sessionId);
      } else {
        const updated = await send<BuilderSession>(url, body);
        stored.current = { ...updated, progress: p };
        setSession(updated);
      }
    });
  }
  function retrySave() {
    if (retrying) return;
    setRetrying(true);
    void flush()
      .catch(() => {})
      .finally(() => setRetrying(false));
  }
  return (
    <>
      <div className="flex justify-between gap-3">
        <Link className="text-accent" to="/builder">
          ← All topics
        </Link>
        {saveError && (
          <div role="alert" className="text-body">
            {saveError}{" "}
            <button
              type="button"
              className="underline cursor-pointer disabled:opacity-50 disabled:cursor-default"
              disabled={retrying}
              onClick={retrySave}
            >
              {retrying ? "Retrying…" : "Retry save"}
            </button>
          </div>
        )}
      </div>
      {blocker.state === "blocked" && (
        <div role="alert">
          Your changes are unsaved. Waiting for the server.
          <button className={button} onClick={blocker.reset}>
            Stay
          </button>
          <button className={button} onClick={blocker.proceed}>
            Leave without saving
          </button>
        </div>
      )}
      <header className="space-y-2">
        <p className={label}>
          Task {topic.taskType.at(-1)} · {b.level}{" "}
          {b.completedAt ? "· Completed" : ""}
        </p>
        <h1 className="text-title font-semibold">{topic.title}</h1>
      </header>
      <fieldset disabled={!!busy} className="space-y-5 min-w-0">
        <div className={row}>
          {topic.blueprint.map((x, n) => (
            <button
              key={n}
              className={!final && n === i ? primary : button}
              disabled={
                n > 0 &&
                !p.paragraphs
                  .slice(0, n)
                  .every((x) => x.text.trim() && same(x.sentences, x.wovenFrom))
              }
              onClick={() => edit({ ...p, index: n, stage: "sentences" })}
            >
              {n + 1}. {x.title}
            </button>
          ))}
          <button
            className={final ? primary : button}
            disabled={!allWoven}
            onClick={assemble}
          >
            Full essay
          </button>
        </div>
        <div
          className={
            "grid gap-5 items-start " +
            (prompt.open
              ? "lg:grid-cols-[minmax(0,1fr)_minmax(0,2fr)]"
              : "max-w-4xl mx-auto")
          }
        >
          <section
            className={cardClasses({
              padding: "none",
              className:
                "p-5 sm:p-6 min-w-0" +
                (prompt.open
                  ? " lg:sticky lg:top-20 lg:max-h-[80vh] lg:flex lg:flex-col"
                  : ""),
            })}
          >
            <div className="flex items-center justify-between gap-2">
              <h2 className="font-semibold">Writing prompt</h2>
              <CardToggle
                open={prompt.open}
                onToggle={prompt.toggle}
                controls={prompt.bodyId}
                label="Writing prompt"
              />
            </div>
            <div
              id={prompt.bodyId}
              hidden={!prompt.open}
              className="mt-4 space-y-4 min-h-0 overflow-auto"
            >
              <p className="whitespace-pre-line">{topic.promptText}</p>
              {(topic.chartSpec || topic.imageUrl) && (
                <TaskVisualRenderer
                  chartSpecDirect={topic.chartSpec}
                  imageDataUrl={topic.imageUrl}
                />
              )}
            </div>
          </section>
          <section className={card}>
            <p className={label}>
              {final
                ? "03 · Full essay"
                : batch
                  ? "01 · Sentence craft"
                  : "02 · Weave paragraph"}
            </p>
            <h2 className="text-heading font-semibold">
              {final ? "Review your essay" : plan.title}
            </h2>
            {batch ? (
              plan.slots.map((slot, n) => (
                <div key={n} className="space-y-2 border-t border-line pt-4">
                  <label className="font-semibold" htmlFor={"sentence" + n}>
                    {n + 1}. {slot.role}
                  </label>
                  {b.level === "intermediate" ? (
                    <CollapseDetails
                      summary="Craft hint"
                      summaryClassName="w-fit text-accent"
                    >
                      {slot.technique}
                    </CollapseDetails>
                  ) : (
                    <p className="text-body">{slot.technique}</p>
                  )}
                  {b.level === "beginner" && (
                    <div className={row}>
                      {[slot.starter, ...slot.wordBank].map((word, k) => (
                        <button
                          className="px-3 py-1 rounded-full text-label bg-accent-soft cursor-pointer"
                          key={k}
                          onClick={() =>
                            sentence(
                              n,
                              (
                                w.sentences[n].trimEnd() +
                                " " +
                                word +
                                " "
                              ).trimStart(),
                            )
                          }
                        >
                          {word}
                        </button>
                      ))}
                    </div>
                  )}
                  <GrowingTextarea
                    id={"sentence" + n}
                    rows={4}
                    maxLength={950}
                    value={w.sentences[n]}
                    onChange={(e) => sentence(n, e.target.value)}
                  />
                  {cards
                    .filter((c) => c.slotId === n)
                    .map((c) => (
                      <Feedback key={c.slotId + c.suggestion} advice={c} />
                    ))}
                </div>
              ))
            ) : (
              <>
                <p>
                  {final
                    ? "Check how each paragraph develops your thesis or overview. Read the transitions aloud."
                    : "Keep one main idea. Replace repetition with references like “This shift” or “Such policies” and smooth the transitions."}
                </p>
                {stale && (
                  <div className="bg-accent-soft p-4 rounded-xl space-y-2">
                    <p>Earlier writing changed. Your edits are still here.</p>
                    <div className={row}>
                      {[false, true].map((rebuild) => (
                        <button
                          key={String(rebuild)}
                          className={button}
                          onClick={() =>
                            final
                              ? edit({
                                  ...p,
                                  assembledFrom: texts,
                                  essay: rebuild ? texts.join("\n\n") : p.essay,
                                })
                              : paragraph({
                                  wovenFrom: w.sentences,
                                  text: rebuild
                                    ? w.sentences.join(" ")
                                    : w.text,
                                })
                          }
                        >
                          {rebuild
                            ? "Rebuild from earlier writing"
                            : "Keep my edits"}
                        </button>
                      ))}
                    </div>
                  </div>
                )}
                <GrowingTextarea
                  aria-label={final ? "Full essay" : "Woven paragraph"}
                  rows={final ? 20 : 12}
                  maxLength={final ? 20000 : 4998}
                  value={final ? p.essay : w.text}
                  onChange={(e) =>
                    final
                      ? edit({ ...p, essay: e.target.value })
                      : paragraph({ text: e.target.value })
                  }
                />
                {final && (
                  <p>
                    {countEssayWords(p.essay)} words · Minimum{" "}
                    {getMinimumWords(topic.taskType)}
                  </p>
                )}
                {cards.map((c, n) => (
                  <Feedback key={n + c.suggestion} advice={c} />
                ))}
              </>
            )}
            <div className="space-y-2 border-t border-line pt-4">
              <p className="text-body">
                {b.imported
                  ? "Restored essay · Manual writing only"
                  : !ai
                    ? unavailable
                    : !b.countedAt && home.keySource === "platform"
                      ? "The first check uses one guided essay. Later checks are included."
                      : "Checks are optional."}
              </p>
              <button
                className={button}
                disabled={!ai || !ready || left <= 0 || cards.length > 0}
                onClick={() => act("check-" + p.stage)}
              >
                {final
                  ? "Final flow check"
                  : batch
                    ? "Check sentences"
                    : "Check paragraph"}{" "}
                · {left} left
              </button>
              {notice}
            </div>
            <div className={row}>
              {batch ? (
                <button
                  className={primary}
                  disabled={!filled}
                  onClick={() =>
                    paragraph(
                      w.wovenFrom
                        ? {}
                        : {
                            text: w.sentences.join(" "),
                            wovenFrom: w.sentences,
                          },
                      "paragraph",
                    )
                  }
                >
                  Weave paragraph →
                </button>
              ) : final ? (
                <>
                  <button
                    disabled={!ready || !!b.completedAt}
                    className={button}
                    onClick={() => act("complete")}
                  >
                    {b.completedAt ? "Completed" : "Finish without grading"}
                  </button>
                  {initial.graded && initial.linkedSessionId ? (
                    <Link
                      className={primary}
                      to={"/session/" + initial.linkedSessionId}
                    >
                      View grade and redraft →
                    </Link>
                  ) : (
                    <button
                      disabled={!ready || !ai}
                      className={primary}
                      onClick={() => act("promote-to-exam")}
                    >
                      Grade with full IELTS Examiner · 1 evaluation
                    </button>
                  )}
                </>
              ) : (
                <>
                  <button
                    className={button}
                    onClick={() => edit({ ...p, stage: "sentences" })}
                  >
                    Edit sentences
                  </button>
                  <button
                    className={primary}
                    disabled={!ready || (i === 3 && !allWoven)}
                    onClick={() =>
                      i === 3
                        ? assemble()
                        : edit({ ...p, index: i + 1, stage: "sentences" })
                    }
                  >
                    {i === 3 ? "Assemble essay" : "Next paragraph"} →
                  </button>
                </>
              )}
            </div>
          </section>
        </div>
      </fieldset>
    </>
  );
}
