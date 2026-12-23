import { useState, useSyncExternalStore } from "react";
import { AlertTriangle, CheckCircle2, Info, Moon, Sparkles, Sun, BookOpen } from "lucide-react";
import {
  Badge,
  BandScore,
  Button,
  Card,
  CollapseDetails,
  CollapseToggle,
  CriterionBadge,
  Dialog,
  EmptyState,
  Field,
  Input,
  Notice,
  ProgressBar,
  SectionHeader,
  Select,
  Tabs,
  Textarea,
} from "@/components/ui";
import { CRITERION_TOKENS, type CriterionKey } from "@/lib/theme-tokens";

const SURFACE_SWATCHES = [
  { name: "Canvas", token: "--bg-canvas", cls: "bg-canvas" },
  { name: "Surface", token: "--bg-surface", cls: "bg-surface" },
  { name: "Elevated", token: "--bg-elevated", cls: "bg-elevated" },
  { name: "Subtle", token: "--bg-subtle", cls: "bg-subtle" },
  { name: "Hover", token: "--bg-hover", cls: "bg-hover" },
];

const SEMANTIC_SWATCHES = [
  { name: "Accent", token: "--accent-primary", cls: "bg-accent text-accent-fg" },
  { name: "Accent Soft", token: "--accent-soft", cls: "bg-accent-soft text-accent" },
  { name: "Warm", token: "--accent-warm", cls: "bg-warm text-white" },
  { name: "Warm Soft", token: "--accent-warm-soft", cls: "bg-warm-soft text-warm" },
  { name: "Success", token: "--status-success", cls: "bg-success text-white" },
  { name: "Success Soft", token: "--status-success-soft", cls: "bg-success-soft text-success" },
  { name: "Danger", token: "--status-danger", cls: "bg-danger text-white" },
  { name: "Danger Soft", token: "--status-danger-soft", cls: "bg-danger-soft text-danger" },
];

const CRITERIA: CriterionKey[] = ["TA_TR", "CC", "LR", "GRA", "L1", "SPELLING"];

function subscribeTheme(callback: () => void) {
  const observer = new MutationObserver(callback);
  observer.observe(document.documentElement, { attributes: true, attributeFilter: ["class"] });
  return () => observer.disconnect();
}

function subscribeReducedMotion(callback: () => void) {
  const mq = window.matchMedia("(prefers-reduced-motion: reduce)");
  mq.addEventListener("change", callback);
  return () => mq.removeEventListener("change", callback);
}

export default function DesignSystemPage() {
  const [tab, setTab] = useState<"tokens" | "primitives" | "patterns" | "a11y">("tokens");
  const [collapseOpen, setCollapseOpen] = useState(false);
  const [dialogOpen, setDialogOpen] = useState(false);
  const [dismissedNotice, setDismissedNotice] = useState(false);

  const dark = useSyncExternalStore(
    subscribeTheme,
    () => document.documentElement.classList.contains("dark"),
    () => false,
  );

  const reducedMotion = useSyncExternalStore(
    subscribeReducedMotion,
    () => window.matchMedia("(prefers-reduced-motion: reduce)").matches,
    () => false,
  );

  function toggleTheme() {
    const next = !dark;
    document.documentElement.classList.toggle("dark", next);
    try {
      localStorage.setItem("fe-theme", next ? "dark" : "light");
    } catch {
      // ignore storage errors
    }
  }

  return (
    <div className="min-h-screen bg-canvas text-ink">
      <header className="sticky top-0 z-20 border-b border-line bg-surface/95 backdrop-blur-md">
        <div className="max-w-5xl mx-auto px-4 sm:px-6 h-16 flex items-center justify-between gap-4">
          <div className="flex items-center gap-3">
            <span className="font-serif text-heading font-bold text-ink">Calm Study</span>
            <Badge tone="accent">Dev Catalog</Badge>
          </div>
          <div className="flex items-center gap-2">
            <Badge tone={reducedMotion ? "warm" : "neutral"}>
              {reducedMotion ? "Reduced motion: ON" : "Reduced motion: OFF"}
            </Badge>
            <Button variant="secondary" size="sm" onClick={toggleTheme}>
              {dark ? <Sun className="w-4 h-4" /> : <Moon className="w-4 h-4" />}
              {dark ? "Light mode" : "Dark mode"}
            </Button>
          </div>
        </div>
      </header>

      <main className="max-w-5xl mx-auto px-4 sm:px-6 py-8 space-y-8">
        <SectionHeader
          as="h1"
          eyebrow="Escribot Design System"
          title="Foundations, Primitives & IELTS Patterns"
          description="Code-first single source of truth built on src/styles/tokens.css and src/components/ui/. Dev-only route — zero bytes shipped to production."
        />

        <Tabs
          ariaLabel="Design system sections"
          value={tab}
          onChange={setTab}
          items={[
            { value: "tokens", label: "Foundations & Tokens" },
            { value: "primitives", label: "UI Primitives" },
            { value: "patterns", label: "IELTS Patterns" },
            { value: "a11y", label: "A11y & Theme Checks" },
          ]}
        />

        {tab === "tokens" && (
          <div className="space-y-6">
            <Card padding="lg" className="space-y-4">
              <SectionHeader title="Surfaces" description="Layered green-grey neutrals that separate canvas, cards, and interactive controls." />
              <div className="grid grid-cols-2 sm:grid-cols-5 gap-3">
                {SURFACE_SWATCHES.map((s) => (
                  <div key={s.token} className="space-y-1.5">
                    <div className={`h-16 rounded-xl border border-line-strong ${s.cls}`} />
                    <div className="text-label font-medium text-ink">{s.name}</div>
                    <div className="text-caption font-mono text-ink-muted">{s.token}</div>
                  </div>
                ))}
              </div>
            </Card>

            <Card padding="lg" className="space-y-4">
              <SectionHeader title="Brand & Semantic Accents" description="One deep-green primary accent. Red is reserved strictly for errors and GRA/L1 spans." />
              <div className="grid grid-cols-2 sm:grid-cols-4 gap-3">
                {SEMANTIC_SWATCHES.map((s) => (
                  <div key={s.token} className="space-y-1.5">
                    <div className={`h-14 rounded-xl border border-line flex items-end p-2.5 text-caption font-medium ${s.cls}`}>
                      Aa
                    </div>
                    <div className="text-label font-medium text-ink">{s.name}</div>
                    <div className="text-caption font-mono text-ink-muted">{s.token}</div>
                  </div>
                ))}
              </div>
            </Card>

            <Card padding="lg" className="space-y-4">
              <SectionHeader title="Typography Scale" description="Relative sizes across Display (Plus Jakarta Sans), UI (Inter), Reading (Source Serif 4), and Mono (IBM Plex Mono)." />
              <div className="space-y-3 divide-y divide-line">
                <div className="pt-2">
                  <span className="text-caption font-mono text-ink-muted">text-display · 3rem</span>
                  <p className="font-serif text-display font-bold text-ink">Calm Study</p>
                </div>
                <div className="pt-3">
                  <span className="text-caption font-mono text-ink-muted">text-title · 2rem</span>
                  <p className="font-serif text-title font-bold text-ink">Academic IELTS Studio</p>
                </div>
                <div className="pt-3">
                  <span className="text-caption font-mono text-ink-muted">text-heading · 1.5rem</span>
                  <p className="font-serif text-heading font-semibold text-ink">Evaluation Summary</p>
                </div>
                <div className="pt-3">
                  <span className="text-caption font-mono text-ink-muted">editorial-prose · 1.125rem</span>
                  <p className="editorial-prose text-ink">
                    Long-form essays are written and read in Source Serif 4 with generous line height for sustained focus.
                  </p>
                </div>
                <div className="pt-3">
                  <span className="text-caption font-mono text-ink-muted">text-body · 1rem / text-label · 0.875rem / text-caption · 0.75rem</span>
                  <p className="text-body text-ink">Standard interface copy in Inter.</p>
                  <p className="text-label text-ink-secondary">Secondary label & form control copy.</p>
                  <p className="text-caption text-ink-muted">Caption metadata · Band 7.5 · 284 words</p>
                </div>
              </div>
            </Card>
          </div>
        )}

        {tab === "primitives" && (
          <div className="space-y-6">
            <Card padding="lg" className="space-y-4">
              <SectionHeader title="Buttons" description="One primary action per area; disabled buttons read as neutral rather than faded accent." />
              <div className="flex flex-wrap items-center gap-3">
                <Button variant="primary">Primary</Button>
                <Button variant="secondary">Secondary</Button>
                <Button variant="ghost">Ghost</Button>
                <Button variant="danger">Danger</Button>
                <Button variant="primary" disabled>
                  Disabled
                </Button>
              </div>
              <div className="flex flex-wrap items-center gap-3 pt-2 border-t border-line">
                <Button variant="primary" size="sm">
                  Small
                </Button>
                <Button variant="primary" size="md">
                  Medium (default)
                </Button>
                <Button variant="primary" size="lg">
                  Large CTA
                </Button>
              </div>
            </Card>

            <Card padding="lg" className="space-y-4">
              <SectionHeader title="Form Fields" description="Unified 44px height (field) and 36px compact toolbar height (field-sm)." />
              <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                <Field label="Short Title" htmlFor="ds-input" hint="Shown in your Studio prompt list.">
                  <Input id="ds-input" placeholder="Cambridge 18 Test 2" />
                </Field>
                <Field label="Task Archetype" htmlFor="ds-select">
                  <Select id="ds-select" defaultValue="line">
                    <option value="line">Line Graph (Trends Over Time)</option>
                    <option value="bar">Bar Chart (Comparative Categories)</option>
                    <option value="opinion">Opinion Essay</option>
                  </Select>
                </Field>
                <Field label="Invalid Example" htmlFor="ds-err" error="Please enter at least 150 words.">
                  <Input id="ds-err" defaultValue="Too short" />
                </Field>
                <Field label="Compact Input" htmlFor="ds-sm">
                  <Input id="ds-sm" fieldSize="sm" placeholder="Compact toolbar search..." />
                </Field>
              </div>
              <Field label="Essay Notes" htmlFor="ds-textarea">
                <Textarea id="ds-textarea" rows={3} placeholder="Outline your main arguments..." />
              </Field>
            </Card>

            <Card padding="lg" className="space-y-4">
              <SectionHeader title="Collapsible Sections" description="One arrow everywhere: down while closed, up while open. The label names the content and does not change." />
              <div className="space-y-2">
                <CollapseToggle
                  open={collapseOpen}
                  onToggle={() => setCollapseOpen((o) => !o)}
                  icon={<BookOpen className="w-3.5 h-3.5" />}
                >
                  Model answer
                </CollapseToggle>
                {collapseOpen && <p className="text-body text-ink-secondary">The section&apos;s content.</p>}
              </div>
              <CollapseDetails summary="Native details">
                <p className="text-body text-ink-secondary">The section&apos;s content.</p>
              </CollapseDetails>
            </Card>

            <Card padding="lg" className="space-y-4">
              <SectionHeader title="Badges, Notices & Progress" />
              <div className="flex flex-wrap gap-2">
                <Badge tone="neutral">Neutral</Badge>
                <Badge tone="accent">Accent</Badge>
                <Badge tone="warm">Warm</Badge>
                <Badge tone="success">Success</Badge>
                <Badge tone="danger">Danger</Badge>
              </div>
              <div className="space-y-3">
                <Notice tone="info" icon={<Info className="w-4 h-4" />} title="Informational notice">
                  Neutral status message with calm contrast.
                </Notice>
                {!dismissedNotice && (
                  <Notice
                    tone="accent"
                    icon={<Sparkles className="w-4 h-4 text-accent" />}
                    title="Pro allowance available"
                    onDismiss={() => setDismissedNotice(true)}
                  >
                    Dismissible accent notice using the shared Notice primitive.
                  </Notice>
                )}
                <Notice tone="warm" icon={<AlertTriangle className="w-4 h-4 text-warm" />}>
                  Warm advisory notice for capacity or exam warnings.
                </Notice>
                <Notice tone="success" icon={<CheckCircle2 className="w-4 h-4" />}>
                  Success notice for completed billing or saved settings.
                </Notice>
                <Notice tone="danger" title="Something went wrong">
                  Danger alert with role=&quot;alert&quot; for immediate screen-reader announcement.
                </Notice>
              </div>
              <div className="space-y-2 pt-2">
                <ProgressBar value={72} tone="accent" label="Monthly progress" />
                <ProgressBar value={88} tone="warm" label="Near limit" />
                <ProgressBar value={100} tone="danger" label="Limit reached" />
              </div>
            </Card>

            <Card padding="lg" className="space-y-4">
              <SectionHeader
                title="Native Dialog & Empty State"
                description="Built on native <dialog> showModal() for free focus trapping, Escape handling, and top-layer stacking."
                action={
                  <Button variant="primary" onClick={() => setDialogOpen(true)}>
                    Open Dialog
                  </Button>
                }
              />
              <EmptyState
                icon={<BookOpen className="w-5 h-5" />}
                title="No saved prompts yet"
                description="Upload a prep-book chart or generate a fresh IELTS Writing task to get started."
                action={<Button variant="primary">Generate Task</Button>}
              />
              <Dialog
                open={dialogOpen}
                onClose={() => setDialogOpen(false)}
                title="Native Dialog Preview"
                description="Press Escape or click the backdrop to dismiss. Focus stays trapped inside while open."
                footer={
                  <>
                    <Button variant="secondary" onClick={() => setDialogOpen(false)}>
                      Cancel
                    </Button>
                    <Button variant="primary" onClick={() => setDialogOpen(false)}>
                      Confirm
                    </Button>
                  </>
                }
              >
                <p className="text-body text-ink-secondary">
                  All Calm Study modals use this shared primitive. Only the authentic Inspera exam
                  simulator keeps its own isolated exam-paper modal styling.
                </p>
              </Dialog>
            </Card>
          </div>
        )}

        {tab === "patterns" && (
          <div className="space-y-6">
            <Card padding="lg" className="space-y-4">
              <SectionHeader
                title="IELTS Diagnostic Rubric & Band Scores"
                description="Shared badges, band pills, and inline essay span highlights across Coach, Evaluation, Drills, and Analytics."
              />
              <div className="flex flex-wrap items-center gap-2">
                {CRITERIA.map((c) => (
                  <CriterionBadge key={c} criterion={c} showFullLabel />
                ))}
              </div>
              <div className="flex flex-wrap items-center gap-3 pt-2">
                <BandScore score={6.5} target={7.5} label="Current" size="sm" />
                <BandScore score={7.5} target={7.5} label="Target Met" size="md" />
                <BandScore score={8.0} target={7.5} size="lg" />
              </div>
              <div className="p-4 rounded-xl bg-subtle editorial-prose text-ink space-y-2">
                <p>
                  While <span className="span-mark span-TA_TR">some argue that urbanization</span>{" "}
                  accelerates growth, <span className="span-mark span-CC">however, it also</span>{" "}
                  places <span className="span-mark span-LR">big pressure</span> on{" "}
                  <span className="span-mark span-GRA">public infrastructures which is</span>{" "}
                  especially visible when <span className="span-mark span-L1">making a decision</span>.
                </p>
                <div className="flex flex-wrap gap-2 pt-2 font-sans">
                  {CRITERIA.filter((c) => c !== "SPELLING").map((c) => (
                    <span key={c} className="text-caption text-ink-muted">
                      <strong className="text-ink">{CRITERION_TOKENS[c].code}</strong>: {CRITERION_TOKENS[c].label}
                    </span>
                  ))}
                </div>
              </div>
            </Card>
          </div>
        )}

        {tab === "a11y" && (
          <Card padding="lg" className="space-y-4">
            <SectionHeader
              title="Interactive Accessibility & Theme Verification"
              description="Use Tab / Shift+Tab, Arrow keys on Tabs, Escape on Dialogs, and the Light/Dark toggle above to verify compliance."
            />
            <ul className="space-y-2.5 text-body text-ink-secondary list-disc pl-5">
              <li>
                <strong className="text-ink">Keyboard focus rings:</strong> Every interactive primitive uses a 2px{" "}
                <code className="font-mono text-label">--accent-primary</code> focus-visible outline with 2px offset.
              </li>
              <li>
                <strong className="text-ink">Native modal semantics:</strong> <code className="font-mono text-label">&lt;Dialog&gt;</code>{" "}
                uses native <code className="font-mono text-label">showModal()</code> for top-layer focus trapping and Escape dismissal.
              </li>
              <li>
                <strong className="text-ink">ARIA live regions:</strong> <code className="font-mono text-label">&lt;Notice&gt;</code>{" "}
                defaults to <code className="font-mono text-label">role=&quot;status&quot;</code> and switches to{" "}
                <code className="font-mono text-label">role=&quot;alert&quot;</code> for <code className="font-mono text-label">tone=&quot;danger&quot;</code>.
              </li>
              <li>
                <strong className="text-ink">Reduced motion:</strong> Current OS preference is{" "}
                <strong className="text-ink">{reducedMotion ? "Reduce" : "No preference"}</strong>. Animations in{" "}
                <code className="font-mono text-label">globals.css</code> are wrapped in{" "}
                <code className="font-mono text-label">@media (prefers-reduced-motion: no-preference)</code>.
              </li>
              <li>
                <strong className="text-ink">Inspera isolation:</strong> The computer-delivered exam simulator keeps its authentic{" "}
                <code className="font-mono text-label">.inspera-shell</code> styling isolated from Calm Study tokens.
              </li>
            </ul>
          </Card>
        )}
      </main>
    </div>
  );
}
