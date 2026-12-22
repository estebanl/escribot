import type { ComponentProps } from "react";
import { Link, useLoaderData } from "react-router";
import { AnalyticsClient } from "@/components/AnalyticsClient";
import { AppShell } from "@/components/AppShell";
import { Card } from "@/components/ui";
import { loadJson, requireUser } from "@/lib/api";

type AnalyticsData = ComponentProps<typeof AnalyticsClient> & {
  builderSummary: { completed: number; inProgress: number; paragraphs: number; recent: { id: string; title: string }[] };
};

export async function loader({ request }: { request: Request }) {
  const [user, analytics] = await Promise.all([
    requireUser(request),
    loadJson<AnalyticsData>("/api/pages/analytics", request),
  ]);
  return { user, analytics };
}

export function AnalyticsPage() {
  const { user, analytics } = useLoaderData<typeof loader>();
  return (
    <AppShell user={user}>
      <Card as="section" padding="md" className="max-w-5xl mx-auto mt-6">
        <Link to="/builder" className="text-accent font-semibold">Essay Builder →</Link>
        <p>{analytics.builderSummary.completed} completed · {analytics.builderSummary.inProgress} in progress · {analytics.builderSummary.paragraphs} paragraphs crafted</p>
        {analytics.builderSummary.recent.map(b => <Link key={b.id} className="block text-label mt-2 hover:underline" to={"/builder/" + b.id}>{b.title}</Link>)}
      </Card>
      <AnalyticsClient {...analytics} />
    </AppShell>
  );
}
