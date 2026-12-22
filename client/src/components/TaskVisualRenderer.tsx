import { useEffect, useState } from "react";
import {
  ResponsiveContainer,
  LineChart,
  Line,
  BarChart,
  Bar,
  PieChart,
  Pie,
  Cell,
  ComposedChart,
  XAxis,
  YAxis,
  CartesianGrid,
  Tooltip,
  Legend,
} from "recharts";
import { ZoomIn, Compass, BarChart2, FileText } from "lucide-react";
import { Dialog } from "@/components/ui";
import { normalizeChartSpec } from "@/lib/chart-utils";
import { EXAM_CHART_CHROME, EXAM_CHART_PALETTE } from "@/lib/theme-tokens";
import { ProcessDiagram } from "./ProcessDiagram";
import type {
  ChartSpec,
  ComparisonMapSpec,
  MapFeatureCategory,
  MapZoneId,
} from "@/lib/types";

const MAP_CATEGORY_STYLES: Record<
  MapFeatureCategory,
  { bg: string; border: string; text: string; tag: string }
> = {
  nature: {
    bg: "#e6f4ea",
    border: "#68a87b",
    text: "#1b4d2e",
    tag: "Green / Rural",
  },
  residential: {
    bg: "#fef3e2",
    border: "#d99b4e",
    text: "#5c390c",
    tag: "Housing",
  },
  commercial: {
    bg: "#e3f2f6",
    border: "#3b8ea5",
    text: "#134554",
    tag: "Commercial",
  },
  industrial: {
    bg: "#eceff2",
    border: "#7c8998",
    text: "#2c3642",
    tag: "Industrial",
  },
  transport: {
    bg: "#f5ebe6",
    border: "#b56a4c",
    text: "#522514",
    tag: "Transit",
  },
  leisure: {
    bg: "#e2f5f0",
    border: "#2e9c84",
    text: "#104a3d",
    tag: "Leisure",
  },
  civic: {
    bg: "#eef2f8",
    border: "#5a769e",
    text: "#1f3452",
    tag: "Civic / Edu",
  },
};

const ORDERED_ZONES: MapZoneId[] = [
  "NW",
  "N",
  "NE",
  "W",
  "C",
  "E",
  "SW",
  "S",
  "SE",
];

function MapGridCard({
  periodLabel,
  spec,
  features,
}: {
  periodLabel: string;
  spec: ComparisonMapSpec;
  features: ComparisonMapSpec["featuresB"];
}) {
  const byZone = new Map(features.map((f) => [f.zone, f]));

  return (
    <div className="rounded-xl border border-slate-300 bg-white text-slate-900 p-3.5 shadow-xs">
      <div className="flex items-center justify-between mb-2.5 pb-1.5 border-b border-slate-200">
        <span className="font-mono text-caption font-bold uppercase tracking-wider px-2 py-0.5 rounded bg-slate-800 text-white">
          {periodLabel}
        </span>
        <span className="flex items-center gap-1 text-caption font-mono text-slate-500">
          <Compass className="w-3.5 h-3.5" /> N ↑
        </span>
      </div>

      <div className="relative grid grid-cols-[repeat(3,minmax(6rem,1fr))] gap-2 overflow-x-auto">
        {ORDERED_ZONES.map((zone) => {
          const item = byZone.get(zone);
          const style =
            MAP_CATEGORY_STYLES[item?.category || "civic"] ||
            MAP_CATEGORY_STYLES.civic;
          return (
            <div
              key={zone}
              style={{
                backgroundColor: style.bg,
                borderColor: style.border,
                color: style.text,
              }}
              className="relative rounded-lg border p-2.5 min-h-[78px] wrap-anywhere flex flex-col justify-between"
            >
              <div className="flex flex-wrap items-center justify-between gap-1">
                <span className="text-caption font-mono font-semibold opacity-75">
                  {zone}
                </span>
                {item?.changed && (
                  <span className="text-caption font-mono uppercase px-1.5 py-0.2 rounded bg-amber-600 text-white font-semibold">
                    Changed
                  </span>
                )}
              </div>
              <p className="text-caption font-semibold mt-1">
                {item?.label || "Open Land"}
              </p>
              <span className="text-caption opacity-75 mt-1">{style.tag}</span>
            </div>
          );
        })}
      </div>

      {spec.mainRoad === "horizontal" && (
        <div className="mt-2 py-1 px-2.5 rounded bg-slate-200 text-slate-700 text-caption font-mono text-center">
          ═══ Main East–West Arterial Road (bisects Central Corridor) ═══
        </div>
      )}

      {spec.waterway === "coastal_south" && (
        <div className="mt-2 py-1.5 px-3 rounded-lg bg-sky-100 border border-sky-300 text-sky-900 text-caption font-mono text-center">
          ≈≈≈ Southern Harbour &amp; Seafront Channel ≈≈≈
        </div>
      )}
    </div>
  );
}

function SpecContent({
  spec,
  compact = false,
  isNested = false,
}: {
  spec: ChartSpec;
  compact?: boolean;
  isNested?: boolean;
}) {
  const height = compact ? 235 : 305;
  const marginClass = isNested ? "" : "mt-4";

  /* ---------- 1. LINE / BAR / MIXED CHARTS ---------- */
  if (spec.kind === "line" || spec.kind === "bar" || spec.kind === "mixed") {
    if (!Array.isArray(spec.data) || spec.data.length === 0 || !Array.isArray(spec.series) || spec.series.length === 0) {
      return null;
    }
    const yUnit = spec.yAxisUnit || undefined;
    return (
      <div className={`${marginClass} rounded-xl border border-slate-300 bg-white text-slate-900 p-4 shadow-xs`}>
        <div className="mb-3">
          <h3 className="font-sans text-body font-bold text-slate-900">{spec.title}</h3>
          {spec.subtitle && (
            <p className="text-caption text-slate-600 mt-0.5">{spec.subtitle}</p>
          )}
        </div>

        <div style={{ width: "100%", height }}>
          <ResponsiveContainer width="100%" height="100%">
            {spec.kind === "line" ? (
              <LineChart data={spec.data} margin={{ top: 8, right: 16, left: 4, bottom: 4 }}>
                <CartesianGrid strokeDasharray="3 3" stroke={EXAM_CHART_CHROME.grid} />
                <XAxis dataKey={spec.xAxisKey} tick={{ fontSize: 12, fill: EXAM_CHART_CHROME.axis }} />
                <YAxis
                  unit={yUnit}
                  tick={{ fontSize: 12, fill: EXAM_CHART_CHROME.axis }}
                  width="auto"
                />
                <Tooltip
                  contentStyle={{
                    backgroundColor: EXAM_CHART_CHROME.tooltipBg,
                    borderColor: EXAM_CHART_CHROME.tooltipBorder,
                    fontSize: "12px",
                    borderRadius: "8px",
                  }}
                />
                <Legend wrapperStyle={{ fontSize: "12px" }} />
                {spec.series.map((s, i) => (
                  <Line
                    key={s.key}
                    type="monotone"
                    dataKey={s.key}
                    name={s.label}
                    stroke={s.color || EXAM_CHART_PALETTE[i % EXAM_CHART_PALETTE.length]}
                    strokeWidth={2.5}
                    dot={{ r: 3.5 }}
                    activeDot={{ r: 5 }}
                  />
                ))}
              </LineChart>
            ) : spec.kind === "bar" ? (
              <BarChart data={spec.data} margin={{ top: 8, right: 16, left: 4, bottom: 4 }}>
                <CartesianGrid strokeDasharray="3 3" stroke={EXAM_CHART_CHROME.grid} />
                <XAxis dataKey={spec.xAxisKey} tick={{ fontSize: 12, fill: EXAM_CHART_CHROME.axis }} />
                <YAxis
                  unit={yUnit}
                  tick={{ fontSize: 12, fill: EXAM_CHART_CHROME.axis }}
                  width="auto"
                />
                <Tooltip
                  contentStyle={{
                    backgroundColor: EXAM_CHART_CHROME.tooltipBg,
                    borderColor: EXAM_CHART_CHROME.tooltipBorder,
                    fontSize: "12px",
                    borderRadius: "8px",
                  }}
                />
                <Legend wrapperStyle={{ fontSize: "12px" }} />
                {spec.series.map((s, i) => (
                  <Bar
                    key={s.key}
                    dataKey={s.key}
                    name={s.label}
                    fill={s.color || EXAM_CHART_PALETTE[i % EXAM_CHART_PALETTE.length]}
                    radius={[4, 4, 0, 0]}
                  />
                ))}
              </BarChart>
            ) : (
              <ComposedChart data={spec.data} margin={{ top: 8, right: 16, left: 4, bottom: 4 }}>
                <CartesianGrid strokeDasharray="3 3" stroke={EXAM_CHART_CHROME.grid} />
                <XAxis dataKey={spec.xAxisKey} tick={{ fontSize: 12, fill: EXAM_CHART_CHROME.axis }} />
                <YAxis
                  yAxisId="left"
                  unit={yUnit ? ` ${yUnit}` : undefined}
                  tick={{ fontSize: 12, fill: EXAM_CHART_CHROME.axis }}
                  width="auto"
                />
                <YAxis
                  yAxisId="right"
                  orientation="right"
                  unit={spec.yAxisRightUnit || "%"}
                  tick={{ fontSize: 12, fill: EXAM_CHART_CHROME.axis }}
                  width="auto"
                />
                <Tooltip
                  contentStyle={{
                    backgroundColor: EXAM_CHART_CHROME.tooltipBg,
                    borderColor: EXAM_CHART_CHROME.tooltipBorder,
                    fontSize: "12px",
                    borderRadius: "8px",
                  }}
                />
                <Legend wrapperStyle={{ fontSize: "12px" }} />
                {spec.series.map((s, i) =>
                  s.type === "bar" ? (
                    <Bar
                      key={s.key}
                      yAxisId={s.yAxisId || "left"}
                      dataKey={s.key}
                      name={s.label}
                      fill={s.color || EXAM_CHART_PALETTE[i % EXAM_CHART_PALETTE.length]}
                      radius={[4, 4, 0, 0]}
                      barSize={28}
                    />
                  ) : (
                    <Line
                      key={s.key}
                      yAxisId={s.yAxisId || "right"}
                      type="monotone"
                      dataKey={s.key}
                      name={s.label}
                      stroke={s.color || EXAM_CHART_PALETTE[i % EXAM_CHART_PALETTE.length]}
                      strokeWidth={2.5}
                      dot={{ r: 4 }}
                    />
                  )
                )}
              </ComposedChart>
            )}
          </ResponsiveContainer>
        </div>

        {spec.sourceNote && (
          <p className="text-caption text-slate-500 mt-2 font-mono">{spec.sourceNote}</p>
        )}
      </div>
    );
  }

  /* ---------- 2. DUAL / COMPARATIVE PIE CHARTS ---------- */
  if (spec.kind === "pie") {
    return (
      <div className={`${marginClass} rounded-xl border border-slate-300 bg-white text-slate-900 p-4 shadow-xs`}>
        <h3 className="font-sans text-body font-bold text-slate-900">{spec.title}</h3>
        {spec.subtitle && (
          <p className="text-caption text-slate-600 mt-0.5 mb-3">{spec.subtitle}</p>
        )}

        <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
          {spec.charts.map((chart) => (
            <div
              key={chart.label}
              className="rounded-lg border border-slate-200 p-3 bg-slate-50/60"
            >
              <p className="text-caption font-mono font-semibold text-center text-slate-800 mb-1">
                {chart.label}
              </p>
              <div style={{ width: "100%", height: 190 }}>
                <ResponsiveContainer width="100%" height="100%">
                  <PieChart>
                    <Pie
                      data={chart.slices}
                      dataKey="value"
                      nameKey="name"
                      cx="50%"
                      cy="50%"
                      outerRadius={66}
                      label={({ value }) => `${value}${spec.unit}`}
                      labelLine={false}
                    >
                      {chart.slices.map((_, idx) => (
                        <Cell
                          key={idx}
                          fill={EXAM_CHART_PALETTE[idx % EXAM_CHART_PALETTE.length]}
                        />
                      ))}
                    </Pie>
                    <Tooltip
                      formatter={(val) => `${val}${spec.unit}`}
                      contentStyle={{
                        backgroundColor: EXAM_CHART_CHROME.tooltipBg,
                        borderColor: EXAM_CHART_CHROME.tooltipBorder,
                        fontSize: "12px",
                        borderRadius: "8px",
                      }}
                    />
                  </PieChart>
                </ResponsiveContainer>
              </div>
              <div className="space-y-1 mt-1">
                {chart.slices.map((s, idx) => (
                  <div
                    key={s.name}
                    className="flex items-center justify-between text-caption text-slate-700"
                  >
                    <span className="flex items-center gap-1.5 truncate">
                      <span
                        className="w-2.5 h-2.5 rounded-xs shrink-0"
                        style={{
                          backgroundColor: EXAM_CHART_PALETTE[idx % EXAM_CHART_PALETTE.length],
                        }}
                      />
                      <span className="truncate">{s.name}</span>
                    </span>
                    <span className="font-mono font-semibold">
                      {s.value}
                      {spec.unit}
                    </span>
                  </div>
                ))}
              </div>
            </div>
          ))}
        </div>

        {spec.sourceNote && (
          <p className="text-caption text-slate-500 mt-3 font-mono">{spec.sourceNote}</p>
        )}
      </div>
    );
  }

  /* ---------- 3. DATA TABLE ---------- */
  if (spec.kind === "table") {
    return (
      <div className={`${marginClass} rounded-xl border border-slate-300 bg-white text-slate-900 p-4 shadow-xs overflow-x-auto`}>
        <h3 className="font-sans text-body font-bold text-slate-900">{spec.title}</h3>
        {spec.unitNote && (
          <p className="text-caption text-slate-600 mt-0.5 mb-3">{spec.unitNote}</p>
        )}

        <table className="w-full text-left border-collapse text-label tabular-nums">
          <thead>
            <tr className="border-b-2 border-slate-300 bg-slate-100">
              {spec.columns.map((col) => (
                <th
                  key={col}
                  className="py-2.5 px-3 font-semibold text-slate-800 whitespace-nowrap"
                >
                  {col}
                </th>
              ))}
            </tr>
          </thead>
          <tbody className="divide-y divide-slate-200">
            {spec.rows.map((row, rIdx) => (
              <tr key={rIdx} className="hover:bg-slate-50">
                {row.map((cell, cIdx) => (
                  <td
                    key={cIdx}
                    className={`py-2.5 px-3 ${
                      cIdx === 0
                        ? "font-semibold text-slate-900"
                        : "font-mono text-slate-700"
                    }`}
                  >
                    {cell}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>

        {spec.sourceNote && (
          <p className="text-caption text-slate-500 mt-3 font-mono">{spec.sourceNote}</p>
        )}
      </div>
    );
  }

  /* ---------- 4. PROCESS / LIFECYCLE DIAGRAM ---------- */
  if (spec.kind === "process") {
    return (
      <div className={`${marginClass} rounded-xl border border-slate-300 bg-white text-slate-900 p-2 shadow-xs`}>
        <ProcessDiagram spec={spec} />
      </div>
    );
  }

  /* ---------- 5. TWO-PERIOD COMPARISON MAP ---------- */
  if (spec.kind === "map") {
    return (
      <div className={`${marginClass} rounded-xl border border-slate-300 bg-slate-50 text-slate-900 p-4 shadow-xs space-y-3`}>
        <div>
          <h3 className="font-sans text-body font-bold text-slate-900">{spec.title}</h3>
          {spec.subtitle && (
            <p className="text-caption text-slate-600 mt-0.5">{spec.subtitle}</p>
          )}
        </div>

        <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,22rem),1fr))] gap-3.5">
          <MapGridCard
            periodLabel={spec.periodA}
            spec={spec}
            features={spec.featuresA}
          />
          <MapGridCard
            periodLabel={spec.periodB}
            spec={spec}
            features={spec.featuresB}
          />
        </div>
      </div>
    );
  }

  /* ---------- 6. COMPOSITE VISUAL (COMBINED CHARTS & TABLES) ---------- */
  if (spec.kind === "composite") {
    return (
      <div className={`${marginClass} rounded-xl border border-slate-300 bg-white text-slate-900 p-4 shadow-xs space-y-4`}>
        <div>
          <h3 className="font-sans text-body font-bold text-slate-900">{spec.title}</h3>
          {spec.subtitle && (
            <p className="text-caption text-slate-600 mt-0.5">{spec.subtitle}</p>
          )}
        </div>

        <div className="grid grid-cols-1 lg:grid-cols-2 gap-4 items-start">
          {spec.visuals.map((subVisual, idx) => (
            <div key={idx} className="w-full">
              <SpecContent spec={subVisual} compact={compact} isNested />
            </div>
          ))}
        </div>

        {spec.sourceNote && (
          <p className="text-caption text-slate-500 mt-2 font-mono">{spec.sourceNote}</p>
        )}
      </div>
    );
  }

  return null;
}

const STORED_IMAGE_PREFIX = "/api/images/";

/**
 * Whether a stored upload (`/api/images/{id}`) is an SVG. Its URL carries no extension,
 * so ask the server: the response is cached privately and immutably, so the <img> that
 * shows it reuses the same bytes.
 */
function useStoredImageIsSvg(url: string | null | undefined): boolean {
  const [result, setResult] = useState<{ url: string; isSvg: boolean } | null>(
    null
  );
  const stored =
    typeof url === "string" && url.startsWith(STORED_IMAGE_PREFIX) ? url : null;

  useEffect(() => {
    if (!stored) return;
    const controller = new AbortController();
    fetch(stored, { signal: controller.signal })
      .then((res) => {
        const type = res.headers.get("content-type") ?? "";
        setResult({ url: stored, isSvg: res.ok && /^image\/svg\+xml\b/i.test(type) });
      })
      .catch(() => {
        // Aborted or offline: keep the default raster sizing.
      });
    return () => controller.abort();
  }, [stored]);

  return stored !== null && result?.url === stored && result.isSvg;
}

export function TaskVisualRenderer({
  chartSpecJson,
  chartSpecDirect,
  imageDataUrl,
  compact = false,
  isNested = false,
}: {
  chartSpecJson?: string | null;
  chartSpecDirect?: ChartSpec | null;
  imageDataUrl?: string | null;
  compact?: boolean;
  isNested?: boolean;
}) {
  const [zoomed, setZoomed] = useState(false);
  const [activeTab, setActiveTab] = useState<"spec" | "image">("spec");
  const storedImageIsSvg = useStoredImageIsSvg(imageDataUrl);

  let rawSpec: unknown = chartSpecDirect || null;
  if (!rawSpec && chartSpecJson) {
    try {
      rawSpec = JSON.parse(chartSpecJson);
    } catch {
      rawSpec = null;
    }
  }
  const spec: ChartSpec | null = normalizeChartSpec(rawSpec) ?? null;

  if (!imageDataUrl && !spec) return null;

  const isStaticSvg =
    typeof imageDataUrl === "string" &&
    (/\.svg(?:[?#].*)?$/i.test(imageDataUrl.trim()) ||
      /^data:image\/svg\+xml[;,]/i.test(imageDataUrl.trim()) ||
      storedImageIsSvg);
  const imageAlt =
    spec?.title || "Academic IELTS Task 1 official prompt visual or diagram";

  const renderImage = () => (
    <div className={isNested ? "" : "mt-4"}>
      <div className="relative rounded-xl border border-line bg-white p-3 overflow-hidden group">
        <img
          src={imageDataUrl!}
          alt={imageAlt}
          className={`w-full ${
            isStaticSvg && !compact ? "max-h-[560px]" : "max-h-[420px]"
          } object-contain mx-auto rounded`}
        />
        <button
          type="button"
          onClick={() => setZoomed(true)}
          className="absolute top-4 right-4 flex items-center gap-1.5 px-2.5 py-1.5 rounded-lg bg-slate-900/80 text-white text-label font-medium hover:bg-slate-900 transition cursor-pointer"
        >
          <ZoomIn className="w-3.5 h-3.5" />
          <span>Inspect Full Size</span>
        </button>
      </div>

      <Dialog
        open={zoomed}
        onClose={() => setZoomed(false)}
        title={<span className="text-slate-900">{spec?.title || "Task 1 Visual"}</span>}
        size="2xl"
        closeOnBackdrop
        className="bg-white text-slate-900 border-slate-200"
        bodyClassName="p-4"
      >
        <img
          src={imageDataUrl!}
          alt={imageAlt}
          className="w-full max-h-[calc(100dvh-9rem)] object-contain mx-auto"
        />
      </Dialog>
    </div>
  );

  // If only image is available, or a dedicated static SVG illustration is provided
  if (imageDataUrl && (!spec || isStaticSvg)) {
    return renderImage();
  }

  // If only spec is available
  if (!imageDataUrl && spec) {
    return <SpecContent spec={spec} compact={compact} isNested={isNested} />;
  }

  // If BOTH are available (an uploaded image plus an extracted spec)
  return (
    <div className={isNested ? "" : "mt-4"}>
      <div className="flex items-center justify-between gap-2 mb-2 px-1">
        <span className="text-caption font-mono uppercase tracking-wider text-slate-500 font-semibold">
          Task 1 Visual Material
        </span>
        <div className="inline-flex items-center gap-1 p-0.5 rounded-lg bg-slate-100 border border-slate-200">
          <button
            type="button"
            onClick={() => setActiveTab("spec")}
            className={`flex items-center gap-1.5 px-2.5 py-1 rounded-md text-label transition cursor-pointer ${
              activeTab === "spec"
                ? "bg-white text-slate-900 shadow-xs font-semibold"
                : "text-slate-600 hover:text-slate-900"
            }`}
          >
            <BarChart2 className="w-3.5 h-3.5 text-teal-700" />
            <span>Interactive Visual</span>
          </button>
          <button
            type="button"
            onClick={() => setActiveTab("image")}
            className={`flex items-center gap-1.5 px-2.5 py-1 rounded-md text-label transition cursor-pointer ${
              activeTab === "image"
                ? "bg-white text-slate-900 shadow-xs font-semibold"
                : "text-slate-600 hover:text-slate-900"
            }`}
          >
            <FileText className="w-3.5 h-3.5 text-slate-600" />
            <span>Original Exam Paper</span>
          </button>
        </div>
      </div>

      {activeTab === "image" ? (
        renderImage()
      ) : (
        <SpecContent spec={spec!} compact={compact} isNested={true} />
      )}
    </div>
  );
}
