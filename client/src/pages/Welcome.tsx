import { redirect, useLoaderData } from "react-router";
import { WelcomeClient } from "@/components/WelcomeClient";
import { requireUser } from "@/lib/api";
import { loadPlans } from "@/lib/plans";

export async function loader({ request }: { request: Request }) {
  const user = await requireUser(request, { allowNotOnboarded: true });
  if (user.onboarded) throw redirect("/");
  const plans = await loadPlans(request);
  return {
    firstName: user.name.trim().split(/\s+/)[0] ?? "",
    // Only Free has an allowance worth mentioning here.
    freeEssays: user.plan === "free" ? plans.free.evaluationsPerMonth : null,
  };
}

export function WelcomePage() {
  const { firstName, freeEssays } = useLoaderData<typeof loader>();
  return <WelcomeClient firstName={firstName} freeEssays={freeEssays} />;
}
