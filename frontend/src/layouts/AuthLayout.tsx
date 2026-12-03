import type { ReactNode } from "react";
import { Outlet } from "react-router";
import { BookOpenCheck, MessagesSquare, ShieldCheck } from "lucide-react";
import { Logo } from "@/components/common";

const POINTS = [
  {
    icon: MessagesSquare,
    title: "Answers from your own knowledge base",
    text: "The assistant replies with citations to your documents and hands off to a person when it isn't sure.",
  },
  {
    icon: BookOpenCheck,
    title: "Tickets with SLAs built in",
    text: "Priorities, assignment and response targets your whole team can see.",
  },
  {
    icon: ShieldCheck,
    title: "Your data stays yours",
    text: "Every organization is isolated, down to search results and AI context.",
  },
];

/** Split layout for sign-in and sign-up screens; the left column hides below the lg breakpoint. */
export function AuthLayout() {
  return (
    <div className="grid min-h-screen lg:grid-cols-[minmax(0,5fr)_minmax(0,6fr)]">
      <aside className="relative hidden flex-col justify-between overflow-hidden border-r border-line bg-surface px-12 py-10 lg:flex">
        <Logo />
        <div className="max-w-md">
          <p className="text-[2rem] font-semibold leading-tight tracking-tight text-ink">
            Smarter support. Faster solutions. Happier customers.
          </p>
          <ul className="mt-10 space-y-6">
            {POINTS.map(({ icon: Icon, title, text }) => (
              <li key={title} className="flex gap-4">
                <span className="mt-0.5 inline-flex size-9 shrink-0 items-center justify-center rounded-control bg-brand-soft text-brand">
                  <Icon className="size-[1.125rem]" aria-hidden />
                </span>
                <div>
                  <p className="font-medium text-ink">{title}</p>
                  <p className="text-sm text-ink-muted">{text}</p>
                </div>
              </li>
            ))}
          </ul>
        </div>
        <p className="text-sm text-ink-subtle">© {new Date().getFullYear()} SmartSupport AI</p>
        {/* A quiet conversation-thread motif in the corner, echoing the product's subject. */}
        <svg aria-hidden className="pointer-events-none absolute -right-16 bottom-24 w-72 text-brand/[0.07]" viewBox="0 0 200 160" fill="currentColor">
          <rect x="0" y="0" width="140" height="36" rx="18" />
          <rect x="50" y="48" width="150" height="36" rx="18" />
          <rect x="0" y="96" width="110" height="36" rx="18" />
        </svg>
      </aside>

      <main className="flex flex-col px-6 py-8 sm:px-10">
        <div className="lg:hidden">
          <Logo />
        </div>
        <div className="mx-auto flex w-full max-w-[26rem] flex-1 flex-col justify-center py-10">
          <Outlet />
        </div>
      </main>
    </div>
  );
}

export function AuthHeading({ title, description }: { title: string; description?: ReactNode }) {
  return (
    <div className="mb-8">
      <h1 className="text-[1.625rem] font-semibold tracking-tight text-ink">{title}</h1>
      {description && <p className="mt-1.5 text-ink-muted">{description}</p>}
    </div>
  );
}
