import { useEffect, useState } from "react";
import { redirect, useLoaderData, useRevalidator, useSearchParams } from "react-router";
import type { Allowance } from "@/components/AllowanceStrip";
import { AppShell } from "@/components/AppShell";
import { LandingPage } from "@/components/LandingPage";
import type { PromptRecord } from "@/components/PromptModals";
import { StudioHomeClient } from "@/components/StudioHomeClient";
import { getViewer, loadJson, mightBeSignedIn } from "@/lib/api";
import { computeDaysUntilExam } from "@/lib/ielts-utils";
import { canTransformSvg, loadPlans, type PlanCatalog } from "@/lib/plans";

interface StudioData {
  prompts: PromptRecord[];
  recentSessions: Array<{
    id: string;
    mode: string;
    status: string;
    startedAt: string;
    weightedBand: number | null;
    task1Title: string | null;
    task2Title: string | null;
    latestDraftVersion: number;
  }>;
  /** Sessions per uploaded prompt id. */
  promptUsage: Record<string, number>;
  settingsSummary: {
    currentBand: number;
    targetBand: number;
    examDate: string | null;
    nativeLanguage: string;
    l1CoachingEnabled: boolean;
    activeProvider: string;
  };
  allowance: Allowance;
}

interface PublicData {
  user: Awaited<ReturnType<typeof getViewer>>;
  plans: PlanCatalog;
}

/**
 * Signed-out visitors get the marketing page; signed-in users the studio.
 *
 * A browser that wasn't signed in last time gets the marketing page at once, without
 * waiting for the server: after a quiet spell it takes about 30 seconds to start, and
 * the page would be blank until then. The viewer and the plan limits load behind it
 * (`publicData`); if the viewer turns out to be signed in, the page loads again as the studio.
 */
export async function loader({ request }: { request: Request }) {
  if (!mightBeSignedIn()) {
    const publicData: Promise<PublicData> = Promise.all([getViewer(request), loadPlans(request)]).then(
      ([user, plans]) => ({ user, plans })
    );
    // Handled by the page; this keeps a failure from being reported as unhandled first.
    publicData.catch(() => {});
    return { user: null, studio: null, plans: null as PlanCatalog | null, publicData };
  }

  const user = await getViewer(request);
  if (!user) return { user: null, studio: null, plans: await loadPlans(request), publicData: null };
  if (!user.onboarded) throw redirect("/welcome");
  const studio = await loadJson<StudioData>("/api/pages/studio", request);
  return { user, studio, plans: null as PlanCatalog | null, publicData: null };
}

/** The marketing page, shown before the server has answered; see `loader`. */
function EarlyLandingPage({ publicData, deleted }: { publicData: Promise<PublicData>; deleted: boolean }) {
  const [plans, setPlans] = useState<PlanCatalog | null>(null);
  const { revalidate } = useRevalidator();

  useEffect(() => {
    let live = true;
    publicData.then(
      ({ user, plans }) => {
        if (!live) return;
        // Signed in after all: getViewer has remembered it, so the loader now waits for the studio.
        if (user) void revalidate();
        else setPlans(plans);
      },
      () => {
        // The page reads well without the plan numbers; links still work once the server is up.
      }
    );
    return () => {
      live = false;
    };
  }, [publicData, revalidate]);

  return <LandingPage plans={plans} deleted={deleted} />;
}

export function HomePage() {
  const { user, studio, plans, publicData } = useLoaderData<typeof loader>();
  const [searchParams] = useSearchParams();
  const deleted = searchParams.get("deleted") === "1";

  if (publicData) return <EarlyLandingPage publicData={publicData} deleted={deleted} />;
  if (!user || !studio) {
    return plans ? <LandingPage plans={plans} deleted={deleted} /> : null;
  }

  const { examDate, ...summary } = studio.settingsSummary;
  return (
    <AppShell user={user}>
      <StudioHomeClient
        initialPrompts={studio.prompts}
        recentSessions={studio.recentSessions}
        promptUsage={studio.promptUsage}
        settingsSummary={{ ...summary, daysUntilExam: computeDaysUntilExam(examDate) }}
        canTransformSvg={canTransformSvg(user.plan)}
        allowance={studio.allowance}
        email={user.email}
      />
    </AppShell>
  );
}
