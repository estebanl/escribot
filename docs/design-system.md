# Calm Study — Escribot Design System

Escribot uses a code-first design system called **Calm Study**, structured around the four layers of a design system: **Foundations (Tokens)**, **UI Primitives**, **Domain Patterns**, and **Governance**.

In development, visit `/design-system` (lazy-loaded under `import.meta.env.DEV`, zero bytes in production) for a live interactive catalog with light/dark mode switching and accessibility checks.

---

## 1. Foundations & Design Tokens

All visual tokens live in [`client/src/styles/tokens.css`](../client/src/styles/tokens.css), imported by [`client/src/globals.css`](../client/src/globals.css) and mapped directly into Tailwind 4 utilities via `@theme` and `@theme inline`.

### Surfaces & Ink
- **Surfaces:** `bg-canvas`, `bg-surface`, `bg-elevated`, `bg-subtle`, `bg-hover`
- **Ink:** `text-ink`, `text-ink-secondary`, `text-ink-muted`
- **Borders:** `border-line`, `border-line-strong`
- **Shadows:** `shadow-card`, `shadow-float`

### Brand, Status & IELTS Rubric
- **Primary Accent:** `accent`, `accent-hover`, `accent-fg`, `accent-soft` (deep green in light mode, mint in dark mode). One primary action per area.
- **Warm Advisory:** `warm`, `warm-soft`
- **Status:** `success`, `success-soft`, `danger`, `danger-soft`. Red is reserved strictly for errors, destructive actions, and GRA/L1 rubric marks.
- **IELTS Diagnostic Rubric:** `crit-tatr`, `crit-cc`, `crit-lr`, `crit-gra`, `crit-l1` (plus `-bg` variants).
- **Recharts / JS Tokens:** Import `THEME_COLORS`, `CRITERION_TOKENS`, `EXAM_CHART_PALETTE`, and `EXAM_CHART_CHROME` from [`client/src/lib/theme-tokens.ts`](../client/src/lib/theme-tokens.ts) rather than hardcoding hex colors.

### Typography & Radii
- **Families:** `font-sans` (Inter), `font-serif` (Plus Jakarta Sans for headings), `editorial-prose` (Source Serif 4 for essays), `font-mono` (IBM Plex Mono for numbers, timers, and band scores with `tabular-nums`).
- **Scale:** `text-caption`, `text-label`, `text-body`, `text-reading`, `text-heading`, `text-title`, `text-display`.
- **Radii:** `rounded-xs` (4px) through `rounded-3xl` (20px).

---

## 2. UI Primitives (`client/src/components/ui/`)

All interactive primitives are zero-dependency React 19 + Tailwind 4 components exported from [`client/src/components/ui/index.ts`](../client/src/components/ui/index.ts):

| Primitive | Purpose | Key Props |
| :--- | :--- | :--- |
| `Button` / `buttonVariants` | Actions and button-styled `<Link>`s | `variant` (`primary`, `secondary`, `ghost`, `danger`), `size` (`sm`, `md`, `lg`), `fullWidth` |
| `Card` / `cardClasses` | Elevated content surfaces | `as`, `padding` (`none`, `sm`, `md`, `lg`), `radius` (`xl`, `2xl`), `interactive` |
| `Dialog` | Native `<dialog>` modal (`showModal()`) | `open`, `onClose`, `title`, `description`, `size` (`sm`–`2xl`), `footer`, `dismissible`, `closeOnBackdrop` (off by default; leave off for forms) |
| `Field`, `Input`, `Select`, `Textarea` | Unified 44px (`md`) and 36px (`sm`) form controls | `label`, `htmlFor`, `hint`, `error`, `fieldSize` |
| `Notice` | Inline & banner feedback (`role="status"` / `"alert"`) | `tone` (`info`, `accent`, `warm`, `success`, `danger`), `title`, `icon`, `actions`, `onDismiss` |
| `Badge` | Compact status/category pills | `tone` (`neutral`, `accent`, `warm`, `success`, `danger`), `size` (`sm`, `md`) |
| `Tabs` | Segmented tablist with Arrow/Home/End keyboard nav | `items`, `value`, `onChange`, `ariaLabel` |
| `CollapseToggle`, `CollapseDetails`, `CollapseArrow` | Sections that expand and collapse (see below) | `open`, `onToggle`, `icon`; `summary`, `summaryClassName` |
| `ProgressBar` | Accessible progress meter | `value`, `max`, `tone`, `label` |
| `EmptyState` | Centered zero-data card | `icon`, `title`, `description`, `action` |
| `SectionHeader` | Consistent page/section heading with optional action | `eyebrow`, `title`, `description`, `action`, `as` |

**Sections that collapse** always show the same arrow (`CollapseArrow`): down while closed, up while open. The label names the content and does not change ("Model answer", not "Show/Hide model answer"). Use `CardToggle` with `useCardCollapse` (`client/src/components/CardCollapse.tsx`) at the right of a card's header, `CollapseToggle` for a section without a header, and `CollapseDetails` instead of a bare `<details>`. The header stays in place when its section is closed.

**Overriding a primitive's own classes:** `cn` only joins class names, so which of two competing utilities wins depends on their order in the generated CSS, not in `className`. Prefer a prop or variant. When you must replace a class the primitive already sets, mark yours important with a trailing `!` (`text-danger!`, `bg-surface!`).

---

## 3. Domain Patterns & Isolated Skins

- **IELTS Primitives (`client/src/components/ui/Ielts.tsx`):** `CriterionBadge` (TA/TR, CC, LR, GRA, L1, SP) and `BandScore` (tabular-nums score pill highlighting when target band is met).
- **CSS-Only Mechanics (`client/src/globals.css`):** `.growing-field` (auto-growing essay textarea), `.editorial-prose` (long-form essay reading), `.span-mark` + `.span-*` (inline rubric highlights), `.legal-prose`, and `.drill-enter`.
- **Intentional Isolation:** `InsperaSimulator.tsx` (`.inspera-shell`) and IELTS Task 1 exam-paper diagrams (`TaskVisualRenderer.tsx`, `ProcessDiagram.tsx`) intentionally keep their authentic exam-paper styling isolated from Calm Study light/dark tokens.

---

## 4. Accessibility & Governance

- **Keyboard & Focus:** Every interactive primitive renders a 2px `accent` `focus-visible` outline. Modals use native `<dialog>` for top-layer focus trapping and Escape dismissal.
- **Reduced Motion:** All transitions/animations respect `prefers-reduced-motion: no-preference`.
- **Disabled States:** Disabled buttons render as neutral (`bg-subtle`, `text-ink-muted`) rather than faded accent.
- **Drift Check:** Run `npm run check:ds` in `client/` to flag raw hex colors, raw Tailwind palette scales (`red-*`, `emerald-*`, `slate-*`, etc.), legacy CSS classes, or inline `var(--...)` color styles outside isolated exam files.
