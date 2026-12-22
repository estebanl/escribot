// First, before the router module starts the first page's requests.
import "@/lib/watch-server-wake";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { RouterProvider } from "react-router/dom";
import { ServerWakeNotice } from "@/components/ServerWakeNotice";
import { router } from "@/router";
import "./globals.css";

// Dev and production run the same build, so the address decides whether to show the badge.
const isDevSite = window.location.hostname.startsWith("dev.");

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    {isDevSite && (
      <span className="pointer-events-none fixed bottom-1 left-1 z-50 rounded bg-amber-200 px-2 py-0.5 text-xs font-semibold text-amber-950 print:hidden">
        Development
      </span>
    )}
    <RouterProvider router={router} />
  </StrictMode>
);

// A root of its own: the router renders nothing until the first page's data arrives,
// which is exactly when the notice is needed.
const notice = document.body.appendChild(document.createElement("div"));
createRoot(notice).render(
  <StrictMode>
    <ServerWakeNotice />
  </StrictMode>
);
