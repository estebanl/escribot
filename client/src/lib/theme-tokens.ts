/**
 * Typed references to Calm Study CSS design tokens (defined in src/styles/tokens.css).
 * Use these where Tailwind utilities aren't available — primarily Recharts SVG props.
 */

export const THEME_COLORS = {
  canvas: "var(--bg-canvas)",
  surface: "var(--bg-surface)",
  elevated: "var(--bg-elevated)",
  subtle: "var(--bg-subtle)",
  hover: "var(--bg-hover)",
  ink: "var(--ink-primary)",
  inkSecondary: "var(--ink-secondary)",
  inkMuted: "var(--ink-muted)",
  line: "var(--border-subtle)",
  lineStrong: "var(--border-strong)",
  accent: "var(--accent-primary)",
  accentHover: "var(--accent-primary-hover)",
  accentFg: "var(--accent-primary-fg)",
  accentSoft: "var(--accent-soft)",
  warm: "var(--accent-warm)",
  warmSoft: "var(--accent-warm-soft)",
  success: "var(--status-success)",
  successSoft: "var(--status-success-soft)",
  danger: "var(--status-danger)",
  dangerSoft: "var(--status-danger-soft)",
} as const;

export type CriterionKey = "TA_TR" | "CC" | "LR" | "GRA" | "L1" | "SPELLING";

export interface CriterionTokenMeta {
  code: string;
  label: string;
  color: string;
  bg: string;
  spanClass: string;
  badgeClass: string;
}

export const CRITERION_TOKENS: Record<CriterionKey, CriterionTokenMeta> = {
  TA_TR: {
    code: "TA/TR",
    label: "Task Achievement / Response",
    color: "var(--crit-tatr)",
    bg: "var(--crit-tatr-bg)",
    spanClass: "span-TA_TR",
    badgeClass: "bg-crit-tatr-bg text-crit-tatr border-crit-tatr/25",
  },
  CC: {
    code: "CC",
    label: "Coherence & Cohesion",
    color: "var(--crit-cc)",
    bg: "var(--crit-cc-bg)",
    spanClass: "span-CC",
    badgeClass: "bg-crit-cc-bg text-crit-cc border-crit-cc/25",
  },
  LR: {
    code: "LR",
    label: "Lexical Resource",
    color: "var(--crit-lr)",
    bg: "var(--crit-lr-bg)",
    spanClass: "span-LR",
    badgeClass: "bg-crit-lr-bg text-crit-lr border-crit-lr/25",
  },
  SPELLING: {
    code: "SP",
    label: "Spelling",
    color: "var(--crit-lr)",
    bg: "var(--crit-lr-bg)",
    spanClass: "span-SPELLING",
    badgeClass: "bg-crit-lr-bg text-crit-lr border-crit-lr/25",
  },
  GRA: {
    code: "GRA",
    label: "Grammatical Range & Accuracy",
    color: "var(--crit-gra)",
    bg: "var(--crit-gra-bg)",
    spanClass: "span-GRA",
    badgeClass: "bg-crit-gra-bg text-crit-gra border-crit-gra/25",
  },
  L1: {
    code: "L1",
    label: "L1 Transfer",
    color: "var(--crit-l1)",
    bg: "var(--crit-l1-bg)",
    spanClass: "span-L1",
    badgeClass: "bg-crit-l1-bg text-crit-l1 border-crit-l1/25",
  },
};

/**
 * Exam-paper categorical chart palette for IELTS Task 1 visual prompts
 * (always rendered on white exam paper inside TaskVisualRenderer).
 */
export const EXAM_CHART_PALETTE = [
  "#16656e", // Oxford Teal
  "#c55e1b", // Terracotta Amber
  "#2b7a52", // Forest Emerald
  "#475569", // Slate Ink
  "#9a6b25", // Ochre Gold
  "#9e3a2b", // Brick Crimson
] as const;

export const EXAM_CHART_CHROME = {
  grid: "#e2e8f0",
  axis: "#334155",
  tooltipBg: "#ffffff",
  tooltipBorder: "#cbd5e1",
} as const;
