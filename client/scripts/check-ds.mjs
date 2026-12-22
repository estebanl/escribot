#!/usr/bin/env node
/**
 * Lightweight Calm Study Design System drift check.
 * Flags raw hex colors, raw Tailwind palette colors (red/emerald/amber/slate/etc.),
 * and legacy CSS classes (.btn, .pricing-cta, .editorial-surface) outside
 * intentionally isolated exam-paper/simulator files.
 */
import fs from "node:fs";
import path from "node:path";

const ROOT = path.resolve(import.meta.dirname, "../src");

// Intentionally isolated files (authentic exam simulator, exam-paper data visuals, tokens, SVG icons)
const IGNORED_FILES = new Set([
  "styles/tokens.css",
  "lib/theme-tokens.ts",
  "components/InsperaSimulator.tsx",
  "components/ProcessDiagram.tsx",
  "components/ProviderIcon.tsx",
  "components/TaskVisualRenderer.tsx",
]);

const CHECKS = [
  {
    name: "raw-hex-color",
    regex: /#[0-9a-fA-F]{3,8}\b/g,
    message: "Use a Calm Study semantic token (e.g. text-ink, bg-surface, text-accent) instead of a raw hex color.",
  },
  {
    name: "raw-tailwind-palette",
    regex: /\b(?:bg|text|border)-(?:red|rose|emerald|green|amber|yellow|blue|sky|indigo|slate|gray|zinc|neutral)-\d{2,3}\b/g,
    message: "Use semantic Calm Study utilities (danger, success, warm, accent, ink, surface, subtle, line) instead of raw Tailwind palette scales.",
  },
  {
    name: "legacy-css-class",
    regex: /\b(?:btn-primary|btn-secondary|btn-ghost|pricing-cta|pricing-cta-secondary|editorial-surface)\b/g,
    message: "Use <Button>, buttonVariants(), or <Card> from @/components/ui instead of legacy CSS classes.",
  },
  {
    name: "inline-css-var-color",
    regex: /style=\{\{[^}]*var\(--(?:status-|crit-|accent-|bg-|ink-|border-)/g,
    message: "Use Tailwind semantic utilities (text-danger, bg-success-soft, border-accent, etc.) instead of inline var(--...) styles.",
  },
];

function walk(dir) {
  const entries = fs.readdirSync(dir, { withFileTypes: true });
  const files = [];
  for (const entry of entries) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      files.push(...walk(full));
    } else if (/\.(tsx|ts)$/.test(entry.name)) {
      files.push(full);
    }
  }
  return files;
}

let violations = 0;
for (const file of walk(ROOT)) {
  const rel = path.relative(ROOT, file).replaceAll(path.sep, "/");
  if (IGNORED_FILES.has(rel)) continue;
  const content = fs.readFileSync(file, "utf8");
  const lines = content.split("\n");
  lines.forEach((line, idx) => {
    // Skip comment-only lines or explicit brand-asset opt-outs
    if (/^\s*(\/\/|\*)/.test(line) || line.includes("ds-ignore")) return;
    for (const check of CHECKS) {
      check.regex.lastIndex = 0;
      const matches = line.match(check.regex);
      if (matches) {
        for (const match of matches) {
          violations++;
          console.log(`${rel}:${idx + 1} [${check.name}] "${match}" — ${check.message}`);
        }
      }
    }
  });
}

if (violations > 0) {
  console.error(`\nFound ${violations} design system drift violation(s).`);
  process.exit(1);
}

console.log("Design system check passed: 0 drift violations.");
