import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { NavLink, Outlet, useNavigate } from "react-router";
import { toast } from "sonner";
import { BarChart3, Bell, BookOpen, Building2, CreditCard, Inbox, LayoutDashboard, LifeBuoy, LogOut, Menu, MessagesSquare, Settings, ShieldHalf, Sparkles, UserRound, Users, X, type LucideIcon } from "lucide-react";
import { Logo } from "@/components/common";
import { Button } from "@/components/ui/button";
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuLabel,
  DropdownMenuSeparator,
  DropdownMenuTrigger,
} from "@/components/ui/dropdown-menu";
import { Avatar, Badge } from "@/components/ui/surface";
import { useAuth } from "@/context/AuthContext";
import { conversationKeys, conversationsApi } from "@/features/conversations/api";
import { profileApi } from "@/features/profile/api";
import { AvailabilitySwitch, NotificationBell } from "@/features/support/components";
import { ROLE_LABELS, ROLES, type Role } from "@/types/models";
import { cn } from "@/utils/cn";
import { errorMessage } from "@/utils/errors";

interface NavItem {
  to: string;
  label: string;
  /** Optional label for customers (they see "My requests" instead of "Tickets"). */
  customerLabel?: string;
  /** Shows the number of customers waiting in live chat. */
  showWaiting?: boolean;
  icon: LucideIcon;
  roles: Role[];
}

// Only modules with a working backend are listed; AI chat and the knowledge base arrive in later phases.
const NAV: NavItem[] = [
  { to: "/", label: "Dashboard", customerLabel: "Home", icon: LayoutDashboard, roles: [ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer] },
  { to: "/tickets", label: "Tickets", customerLabel: "My requests", icon: Inbox, roles: [ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer] },
  { to: "/conversations", label: "Live chat", icon: MessagesSquare, roles: [ROLES.BusinessAdmin, ROLES.SupportAgent], showWaiting: true },
  { to: "/chat", label: "Chat with us", icon: MessagesSquare, roles: [ROLES.Customer] },
  { to: "/help", label: "Help center", icon: LifeBuoy, roles: [ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer] },
  { to: "/knowledge", label: "Knowledge base", icon: BookOpen, roles: [ROLES.BusinessAdmin, ROLES.SupportAgent] },
  { to: "/notifications", label: "Notifications", icon: Bell, roles: [ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer] },
  { to: "/team/performance", label: "Performance", icon: BarChart3, roles: [ROLES.BusinessAdmin, ROLES.SupportAgent] },
  { to: "/ai", label: "AI insights", icon: Sparkles, roles: [ROLES.BusinessAdmin] },
  { to: "/team", label: "Team", icon: Users, roles: [ROLES.BusinessAdmin] },
  { to: "/settings", label: "Settings", icon: Settings, roles: [ROLES.BusinessAdmin] },
  { to: "/billing", label: "Billing", icon: CreditCard, roles: [ROLES.BusinessAdmin] },
  { to: "/platform", label: "Organizations", icon: Building2, roles: [ROLES.SuperAdmin] },
  { to: "/profile", label: "My profile", icon: UserRound, roles: [ROLES.SuperAdmin, ROLES.BusinessAdmin, ROLES.SupportAgent, ROLES.Customer] },
];

export function AppLayout() {
  const { user, hasRole, isStaff, logout } = useAuth();
  const navigate = useNavigate();
  const [mobileOpen, setMobileOpen] = useState(false);
  // Customers waiting in live chat (kept fresh by real-time updates; polled as a fallback).
  const waitingQuery = useQuery({
    queryKey: conversationKeys.waitingCount,
    queryFn: async () => (await conversationsApi.list({ view: "waiting", page: 1, pageSize: 1 })).totalCount,
    enabled: isStaff,
    refetchInterval: 60_000,
  });
  const waiting = waitingQuery.data ?? 0;
  if (!user) return null;

  const items = NAV.filter((item) => hasRole(...item.roles));
  const isCustomer = !isStaff && !hasRole(ROLES.SuperAdmin);
  const primaryRole = user.roles[0];

  const handleLogout = async () => {
    await logout();
    navigate("/login", { replace: true });
  };

  const sidebar = (
    <nav className="flex h-full flex-col" aria-label="Main">
      <div className="flex h-16 items-center px-5">
        <Logo />
      </div>
      <div className="mx-3 mb-4 rounded-control border border-line bg-canvas px-3 py-2.5">
        <p className="truncate text-sm font-medium text-ink">
          {hasRole(ROLES.SuperAdmin) ? "Platform administration" : user.organizationName}
        </p>
        <p className="text-[0.8125rem] text-ink-muted">{primaryRole ? ROLE_LABELS[primaryRole] : ""}</p>
      </div>
      <ul className="flex-1 space-y-0.5 px-3">
        {items.map(({ to, label, customerLabel, showWaiting, icon: Icon }) => (
          <li key={to}>
            <NavLink
              to={to}
              end={to === "/"}
              onClick={() => setMobileOpen(false)}
              className={({ isActive }) =>
                cn(
                  "flex items-center gap-3 rounded-control px-3 py-2 text-sm font-medium transition-colors",
                  isActive ? "bg-brand-soft text-brand" : "text-ink-muted hover:bg-canvas hover:text-ink",
                )
              }
            >
              <Icon className="size-[1.125rem]" aria-hidden />
              {isCustomer && customerLabel ? customerLabel : label}
              {showWaiting && waiting > 0 && (
                <span className="tabular ml-auto rounded-full bg-warning px-1.5 text-xs font-semibold leading-5 text-white" aria-label={`${waiting} waiting`}>
                  {waiting}
                </span>
              )}
            </NavLink>
          </li>
        ))}
      </ul>
      {hasRole(ROLES.SuperAdmin) && (
        <p className="mx-5 mb-5 flex items-center gap-2 text-[0.8125rem] text-ink-subtle">
          <ShieldHalf className="size-4" aria-hidden /> Signed in with platform access
        </p>
      )}
    </nav>
  );

  return (
    <div className="min-h-screen lg:pl-64">
      {/* Desktop sidebar */}
      <aside className="fixed inset-y-0 left-0 hidden w-64 border-r border-line bg-surface lg:block">{sidebar}</aside>

      {/* Mobile drawer */}
      {mobileOpen && (
        <div className="fixed inset-0 z-40 lg:hidden">
          <div className="absolute inset-0 bg-ink/40" onClick={() => setMobileOpen(false)} aria-hidden />
          <aside className="absolute inset-y-0 left-0 w-72 bg-surface shadow-xl">
            <Button variant="ghost" size="icon" className="absolute right-3 top-3.5" onClick={() => setMobileOpen(false)} aria-label="Close menu">
              <X />
            </Button>
            {sidebar}
          </aside>
        </div>
      )}

      <header className="sticky top-0 z-30 flex h-16 items-center justify-between border-b border-line bg-surface/90 px-4 backdrop-blur sm:px-6">
        <Button variant="ghost" size="icon" className="lg:hidden" onClick={() => setMobileOpen(true)} aria-label="Open menu">
          <Menu />
        </Button>
        <div className="hidden lg:block" />
        <div className="flex items-center gap-2">
        {isStaff && <AvailabilitySwitch />}
        {!hasRole(ROLES.SuperAdmin) && <NotificationBell />}
        <DropdownMenu>
          <DropdownMenuTrigger asChild>
            <button className="flex items-center gap-2.5 rounded-control px-2 py-1.5 hover:bg-canvas" aria-label="Account menu">
              <Avatar name={user.fullName} src={user.avatarUrl} />
              <span className="hidden text-left sm:block">
                <span className="block text-sm font-medium leading-tight text-ink">{user.fullName}</span>
                <span className="block text-[0.8125rem] leading-tight text-ink-muted">{user.email}</span>
              </span>
            </button>
          </DropdownMenuTrigger>
          <DropdownMenuContent>
            <DropdownMenuLabel>{user.email}</DropdownMenuLabel>
            <DropdownMenuSeparator />
            <DropdownMenuItem icon={<UserRound />} onSelect={() => navigate("/profile")}>
              My profile
            </DropdownMenuItem>
            <DropdownMenuItem icon={<LogOut />} tone="danger" onSelect={handleLogout}>
              Sign out
            </DropdownMenuItem>
          </DropdownMenuContent>
        </DropdownMenu>
        </div>
      </header>

      {!user.emailConfirmed && <VerifyEmailBanner />}

      <main className="mx-auto w-full max-w-7xl px-4 py-8 sm:px-6 lg:px-8">
        <Outlet />
      </main>
    </div>
  );
}

function VerifyEmailBanner() {
  const [sending, setSending] = useState(false);
  const [sent, setSent] = useState(false);

  const resend = async () => {
    setSending(true);
    try {
      await profileApi.resendVerification();
      setSent(true);
      toast.success("Verification email sent.");
    } catch (e) {
      toast.error(errorMessage(e));
    } finally {
      setSending(false);
    }
  };

  return (
    <div className="flex flex-wrap items-center justify-between gap-3 border-b border-warning/20 bg-warning-soft px-4 py-2.5 text-sm text-warning sm:px-6">
      <span>
        <Badge tone="warning" className="mr-2">Action needed</Badge>
        Verify your email address to secure your account.
      </span>
      <Button variant="link" size="sm" onClick={resend} loading={sending} disabled={sent} className="text-warning">
        {sent ? "Email sent" : "Resend verification email"}
      </Button>
    </div>
  );
}
