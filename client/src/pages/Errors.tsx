import { useEffect } from "react";
import { isRouteErrorResponse, Link, useRevalidator, useRouteError } from "react-router";
import { Button, buttonVariants } from "@/components/ui";
import { reportClientError } from "@/lib/report-client-error";

/** The not-found page, for unknown addresses and data the viewer may not see. */
export function NotFoundPage() {
  useEffect(() => {
    document.title = "404: This page could not be found.";
  }, []);

  return (
    <main className="min-h-screen flex items-center justify-center px-4 bg-canvas text-ink">
      <div className="flex items-center">
        <h1 className="inline-block mr-5 pr-6 text-title font-medium border-r border-line-strong">
          404
        </h1>
        <h2 className="text-body font-normal">This page could not be found.</h2>
      </div>
    </main>
  );
}

/** Errors of one page (the equivalent of app/error.tsx). A 404 from a loader is the not-found page. */
export function PageError() {
  const error = useRouteError();
  const notFound = isRouteErrorResponse(error) && error.status === 404;
  const { revalidate } = useRevalidator();

  useEffect(() => {
    if (!notFound) reportClientError(errorOf(error));
  }, [error, notFound]);

  if (notFound) return <NotFoundPage />;

  return (
    <main className="min-h-[60vh] flex items-center justify-center px-4 py-16">
      <div className="max-w-md text-center space-y-4">
        <h1 className="font-serif text-title font-semibold text-ink">Something went wrong</h1>
        <p className="text-body text-ink-secondary">
          The error has been reported. Your saved work is safe; try again, or go back to the
          studio.
        </p>
        <div className="flex gap-3 justify-center">
          <Button variant="primary" onClick={() => void revalidate()}>
            Try again
          </Button>
          <Link to="/" className={buttonVariants({ variant: "secondary" })}>
            Back to studio
          </Link>
        </div>
      </div>
    </main>
  );
}

/** Last-resort boundary for errors in the app's own layout (the equivalent of app/global-error.tsx). */
export function RootError() {
  const error = useRouteError();

  useEffect(() => {
    reportClientError(errorOf(error));
    document.title = "Something went wrong — Escribot";
  }, [error]);

  return (
    <div className="font-sans flex min-h-screen items-center justify-center m-0 p-4 bg-canvas text-ink">
      <div className="max-w-md text-center space-y-4">
        <h1 className="font-serif text-title font-semibold text-ink">Something went wrong</h1>
        <p className="text-body text-ink-secondary">The error has been reported. Please try again.</p>
        <Button variant="primary" onClick={() => window.location.reload()}>
          Try again
        </Button>
      </div>
    </div>
  );
}

/** An error answer from a loader becomes an Error, so the report says what failed. */
function errorOf(error: unknown): unknown {
  if (isRouteErrorResponse(error)) {
    const message =
      typeof error.data === "object" && error.data && "error" in error.data
        ? String((error.data as { error: unknown }).error)
        : error.statusText;
    return new Error(`HTTP ${error.status}${message ? `: ${message}` : ""}`);
  }
  return error;
}
