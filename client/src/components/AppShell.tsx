import { Link, useLocation, useNavigate } from "react-router";
import { useSyncExternalStore } from "react";
import {
  Feather,
  Layers,
  BookOpen,
  Zap,
  Bookmark,
  LineChart,
  Settings,
  Sun,
  Moon,
  LogOut,
  Sparkles,
  Shield,
} from "lucide-react";
import { auth } from "@/lib/auth";
import { BillingReturnNotice } from "@/components/BillingReturnNotice";
import { buttonVariants } from "@/components/ui";

const NAV_ITEMS = [
  { href: "/", label: "Studio", icon: BookOpen, id: "nav-studio" },
  { href: "/builder", label: "Builder", icon: Layers, id: "nav-builder" },
  { href: "/drills", label: "Drills", icon: Zap, id: "nav-drills" },
  { href: "/vault", label: "Vault", icon: Bookmark, id: "nav-vault" },
  { href: "/analytics", label: "Progress", icon: LineChart, id: "nav-analytics" },
  { href: "/settings", label: "Settings", icon: Settings, id: "nav-settings" },
];

function subscribeTheme(callback: () => void) {
  const observer = new MutationObserver(callback);
  observer.observe(document.documentElement, {
    attributes: true,
    attributeFilter: ["class"],
  });
  return () => observer.disconnect();
}

export function AppShell({
  children,
  user,
}: {
  children: React.ReactNode;
  user?: { name: string; email: string; plan?: string; canUpgrade?: boolean; isAdmin?: boolean } | null;
}) {
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const dark = useSyncExternalStore(
    subscribeTheme,
    () => document.documentElement.classList.contains("dark"),
    () => false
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

  async function handleSignOut() {
    await auth.signOut();
    navigate("/login");
  }

  return (
    <div className="min-h-screen flex flex-col bg-canvas text-ink">
      <header className="sticky top-0 z-30 border-b border-line bg-surface/95 backdrop-blur-md">
        <div className="max-w-7xl mx-auto px-4 sm:px-6 h-16 flex items-center justify-between gap-4">
          <Link
            to="/"
            id="brand-home-link"
            className="flex items-center gap-2.5 group shrink-0"
          >
            <div className="w-9 h-9 rounded-lg bg-accent text-accent-fg flex items-center justify-center transition-transform group-hover:scale-105">
              <Feather className="w-4 h-4" />
            </div>
            <div>
              <span className="font-serif text-body font-semibold tracking-tight text-ink block">
                Escribot
              </span>
              <span className="text-caption font-mono uppercase tracking-widest text-ink-muted hidden sm:block lg:hidden xl:block">
                Academic IELTS Studio
              </span>
            </div>
          </Link>

          <nav
            aria-label="Primary Navigation"
            className="hidden lg:flex items-center gap-1"
          >
            {NAV_ITEMS.map((item) => {
              const Icon = item.icon;
              const active =
                item.href === "/"
                  ? pathname === "/"
                  : pathname.startsWith(item.href);
              return (
                <Link
                  key={item.href}
                  id={item.id}
                  to={item.href}
                  className={`flex items-center gap-2 px-2 xl:px-3 h-16 border-b-2 text-label font-medium whitespace-nowrap transition ${
                    active
                      ? "border-accent text-ink font-semibold"
                      : "border-transparent text-ink-secondary hover:text-ink hover:border-line-strong"
                  }`}
                >
                  <Icon className="w-4 h-4" />
                  <span>{item.label}</span>
                </Link>
              );
            })}
          </nav>

          <div className="flex items-center gap-2">
            <button
              id="theme-toggle-button"
              type="button"
              onClick={toggleTheme}
              title={dark ? "Switch to light mode" : "Switch to dark mode"}
              className="p-2 rounded-lg border border-line bg-canvas hover:bg-subtle text-ink-secondary hover:text-ink transition cursor-pointer"
            >
              {dark ? <Sun className="w-4 h-4" /> : <Moon className="w-4 h-4" />}
            </button>

            {user?.isAdmin && (
              <Link
                id="admin-link"
                to="/admin"
                title="Admin"
                aria-label="Admin"
                className="p-2 rounded-lg border border-line bg-canvas hover:bg-subtle text-ink-secondary hover:text-ink transition"
              >
                <Shield className="w-4 h-4" />
              </Link>
            )}

            {user?.canUpgrade && (
              <Link
                id="upgrade-link"
                to="/pricing"
                title="Upgrade to Pro"
                aria-label="Upgrade to Pro"
                className={buttonVariants({ variant: "primary", size: "sm", className: "px-3 min-h-9" })}
              >
                <Sparkles className="w-4 h-4" />
                <span className="hidden md:inline lg:hidden xl:inline">Upgrade</span>
              </Link>
            )}

            {user && (
              <button
                id="signout-button"
                type="button"
                onClick={handleSignOut}
                title={`Sign out (${user.email})`}
                className="p-2 rounded-lg border border-line bg-canvas hover:bg-subtle text-ink-secondary hover:text-ink transition cursor-pointer"
              >
                <LogOut className="w-4 h-4" />
              </button>
            )}
          </div>
        </div>
      </header>

      <main className="flex-1 pb-10">
        {pathname !== "/settings" && pathname !== "/pricing" && (
          <BillingReturnNotice proActive={user?.plan ? user.plan !== "free" : undefined} />
        )}
        {children}
      </main>

      <footer className="border-t border-line mb-20 lg:mb-0">
        <nav
          aria-label="Footer"
          className="max-w-7xl mx-auto px-4 sm:px-6 py-4 flex flex-wrap gap-x-5 gap-y-1 text-caption text-ink-muted"
        >
          <Link to="/pricing" className="hover:text-ink">
            Pricing
          </Link>
          <Link to="/terms" className="hover:text-ink">
            Terms
          </Link>
          <Link to="/privacy" className="hover:text-ink">
            Privacy
          </Link>
          {import.meta.env.DEV && (
            <Link to="/design-system" className="hover:text-ink text-accent">
              Design System
            </Link>
          )}
          <span>Not affiliated with the official IELTS partners.</span>
        </nav>
      </footer>

      {/* Mobile Companion Bottom Navigation */}
      <nav
        aria-label="Mobile Navigation"
        className="lg:hidden fixed bottom-0 inset-x-0 z-30 border-t border-line bg-surface/95 backdrop-blur-md px-1 py-1.5 flex items-center gap-1 overflow-x-auto"
      >
        {NAV_ITEMS.map((item) => {
          const Icon = item.icon;
          const active =
            item.href === "/" ? pathname === "/" : pathname.startsWith(item.href);
          return (
            <Link
              key={item.href}
              id={`${item.id}-mobile`}
              to={item.href}
              className={`flex flex-col items-center gap-0.5 flex-1 min-w-fit py-1.5 rounded-lg text-caption font-medium transition ${
                active ? "text-accent font-semibold" : "text-ink-muted hover:text-ink"
              }`}
            >
              <Icon className="w-4 h-4" />
              <span>{item.label}</span>
            </Link>
          );
        })}
      </nav>
    </div>
  );
}
