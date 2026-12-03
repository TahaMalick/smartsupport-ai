import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Link } from "react-router";
import { Bar, BarChart, CartesianGrid, Cell, Legend, Pie, PieChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts";
import { Activity as ActivityIcon, CircleDot, Clock, Gauge, Inbox, MailPlus, Plus, ShieldCheck, Smile, Timer } from "lucide-react";
import { EmptyState, ErrorState, PageHeader, StatTile } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Select } from "@/components/ui/form-controls";
import { Avatar, Badge, Panel, PanelHeader, Skeleton } from "@/components/ui/surface";
import { Table, TBody, TD, TH, THead, TR } from "@/components/ui/table";
import { useAuth } from "@/context/AuthContext";
import { organizationApi, organizationKeys } from "@/features/organization/api";
import { analyticsApi, analyticsKeys } from "@/features/support/api";
import { ticketKeys, ticketsApi } from "@/features/tickets/api";
import { formatMinutes, PriorityLabel, StatusBadge } from "@/features/tickets/components";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { ROLE_LABELS, ROLES, type OrganizationOverview, type Role } from "@/types/models";
import { STATUS_LABELS, type DashboardAnalytics, type TicketStatus } from "@/types/tickets";
import { describeActivity, formatNumber, formatRelative } from "@/utils/format";

const ROLE_COLORS: Record<Role, string> = {
  BusinessAdmin: "#4f46e5",
  SupportAgent: "#0e9f8e",
  Customer: "#a5abc4",
  SuperAdmin: "#1b1f3b",
};

const STATUS_COLORS: Record<TicketStatus, string> = {
  Open: "#4f46e5",
  InProgress: "#d97706",
  Pending: "#a5abc4",
  Resolved: "#0e9f8e",
  Closed: "#5b6178",
};

function greeting() {
  const hour = new Date().getHours();
  return hour < 12 ? "Good morning" : hour < 18 ? "Good afternoon" : "Good evening";
}

export function DashboardPage() {
  const { isStaff } = useAuth();
  return isStaff ? <StaffDashboard /> : <CustomerHome />;
}

// ================================================================ staff

function StaffDashboard() {
  useDocumentTitle("Dashboard");
  const { user, hasRole } = useAuth();
  const [days, setDays] = useState(14);
  const analytics = useQuery({ queryKey: analyticsKeys.dashboard(days), queryFn: () => analyticsApi.dashboard(days) });
  const overview = useQuery({ queryKey: organizationKeys.overview, queryFn: organizationApi.overview });

  return (
    <>
      <PageHeader
        title={`${greeting()}, ${user?.firstName}`}
        description={`Here's how support at ${user?.organizationName} is going.`}
        actions={
          <>
            {hasRole(ROLES.BusinessAdmin) && (
              <Button asChild variant="secondary">
                <Link to="/team?invite=1"><MailPlus /> Invite teammate</Link>
              </Button>
            )}
            <Button asChild>
              <Link to="/tickets?view=unassigned"><Inbox /> Open queue</Link>
            </Button>
          </>
        }
      />

      {analytics.isError ? (
        <Panel><ErrorState error={analytics.error} onRetry={() => analytics.refetch()} /></Panel>
      ) : (
        <>
          <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
            {analytics.isPending ? (
              Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-[7.25rem] rounded-panel" />)
            ) : (
              <Kpis data={analytics.data} />
            )}
          </div>

          <div className="mt-6 grid gap-6 xl:grid-cols-3">
            <Panel className="xl:col-span-2">
              <PanelHeader
                title="Ticket volume"
                description="New and resolved tickets per day"
                actions={
                  <Select value={days} onChange={(e) => setDays(Number(e.target.value))} aria-label="Range" className="h-8 w-32 text-[0.8125rem]">
                    <option value={7}>Last 7 days</option>
                    <option value={14}>Last 14 days</option>
                    <option value={30}>Last 30 days</option>
                  </Select>
                }
              />
              {analytics.isPending ? <Skeleton className="m-5 h-64" /> : <VolumeChart data={analytics.data} />}
            </Panel>
            <Panel>
              <PanelHeader title="Status" description="All tickets by current status" />
              {analytics.isPending ? <Skeleton className="m-5 h-64" /> : <StatusChart data={analytics.data} />}
            </Panel>
          </div>

          <div className="mt-6 grid gap-6 xl:grid-cols-3">
            <Panel className="xl:col-span-2">
              <PanelHeader title="Agent performance" description="Last 30 days" />
              {analytics.isPending ? <Skeleton className="m-5 h-40" /> : <AgentTable data={analytics.data} />}
            </Panel>
            <Panel>
              <PanelHeader title="Team" description="Active members by role" />
              {overview.isPending ? <Skeleton className="m-5 h-48" /> : overview.isError ? <ErrorState error={overview.error} /> : <TeamComposition data={overview.data} />}
            </Panel>
          </div>

          <div className="mt-6 grid gap-6 xl:grid-cols-2">
            <Panel>
              <PanelHeader title="Recently updated tickets" actions={<Button asChild variant="ghost" size="sm"><Link to="/tickets?view=all">View all</Link></Button>} />
              <RecentTickets />
            </Panel>
            <Panel>
              <PanelHeader title="Recent activity" description="Account and security events" />
              {overview.isPending ? <Skeleton className="m-5 h-40" /> : overview.isError ? <ErrorState error={overview.error} /> : <RecentActivity data={overview.data} />}
            </Panel>
          </div>
        </>
      )}
    </>
  );
}

function Kpis({ data }: { data: DashboardAnalytics }) {
  return (
    <>
      <StatTile label="Open tickets" icon={Inbox} value={formatNumber(data.openTickets)} hint={`${formatNumber(data.pendingTickets)} waiting on customers`} />
      <StatTile
        label="Avg. first response"
        icon={Timer}
        value={formatMinutes(data.avgFirstResponseMinutes)}
        hint={<>Avg. resolution {formatMinutes(data.avgResolutionMinutes)}</>}
      />
      <StatTile
        label="Customer satisfaction"
        icon={Smile}
        value={data.csatAverage != null ? `${data.csatAverage.toFixed(1)} / 5` : "—"}
        hint={data.csatResponses ? `${data.csatResponses} ratings in 30 days` : "No ratings yet"}
      />
      <StatTile
        label="SLA compliance"
        icon={ShieldCheck}
        value={data.slaCompliancePercent != null ? `${data.slaCompliancePercent}%` : "—"}
        hint={
          data.aiResolutionRatePercent != null
            ? `AI resolved ${data.aiResolutionRatePercent}% of chats`
            : "Resolved within target, last 30 days"
        }
      />
    </>
  );
}

function VolumeChart({ data }: { data: DashboardAnalytics }) {
  const points = data.volume.map((p) => ({
    ...p,
    label: new Date(`${p.date}T00:00:00`).toLocaleDateString(undefined, { month: "short", day: "numeric" }),
  }));
  const empty = points.every((p) => p.created === 0 && p.resolved === 0);
  if (empty) return <EmptyState icon={ActivityIcon} title="No tickets in this period" description="New and resolved tickets will be charted here." />;

  return (
    <div className="h-72 px-2 py-4">
      <ResponsiveContainer>
        <BarChart data={points} barGap={2} margin={{ top: 4, right: 12, left: -16, bottom: 0 }}>
          <CartesianGrid vertical={false} stroke="#e3e5ee" />
          <XAxis dataKey="label" tickLine={false} axisLine={false} tick={{ fontSize: 12, fill: "#8a90a6" }} interval="preserveStartEnd" minTickGap={16} />
          <YAxis allowDecimals={false} tickLine={false} axisLine={false} tick={{ fontSize: 12, fill: "#8a90a6" }} />
          <Tooltip cursor={{ fill: "#f5f6fa" }} contentStyle={{ borderRadius: 8, borderColor: "#e3e5ee", fontSize: 13 }} />
          <Legend iconType="circle" iconSize={8} wrapperStyle={{ fontSize: 13 }} />
          <Bar dataKey="created" name="New" fill="#4f46e5" radius={[3, 3, 0, 0]} maxBarSize={18} />
          <Bar dataKey="resolved" name="Resolved" fill="#0e9f8e" radius={[3, 3, 0, 0]} maxBarSize={18} />
        </BarChart>
      </ResponsiveContainer>
    </div>
  );
}

function StatusChart({ data }: { data: DashboardAnalytics }) {
  const slices = data.statusDistribution.filter((s) => s.count > 0);
  if (slices.length === 0) return <EmptyState icon={Gauge} title="No tickets yet" />;
  return (
    <div className="p-5">
      <div className="relative mx-auto size-40">
        <ResponsiveContainer>
          <PieChart>
            <Pie data={slices} dataKey="count" nameKey="status" innerRadius={52} outerRadius={76} paddingAngle={2} stroke="none">
              {slices.map((s) => <Cell key={s.status} fill={STATUS_COLORS[s.status]} />)}
            </Pie>
            <Tooltip formatter={(value, name) => [value, STATUS_LABELS[String(name) as TicketStatus] ?? String(name)]} />
          </PieChart>
        </ResponsiveContainer>
        <div className="pointer-events-none absolute inset-0 flex flex-col items-center justify-center">
          <span className="tabular text-2xl font-semibold leading-none">{formatNumber(data.totalTickets)}</span>
          <span className="text-xs text-ink-muted">tickets</span>
        </div>
      </div>
      <ul className="mt-4 space-y-1.5 text-sm">
        {data.statusDistribution.map((s) => (
          <li key={s.status} className="flex items-center justify-between">
            <span className="flex items-center gap-2 text-ink-muted">
              <span className="size-2.5 rounded-full" style={{ background: STATUS_COLORS[s.status] }} aria-hidden />
              {STATUS_LABELS[s.status]}
            </span>
            <span className="tabular font-medium">{s.count}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

function AgentTable({ data }: { data: DashboardAnalytics }) {
  if (data.agentPerformance.length === 0) {
    return <EmptyState icon={Clock} title="No assigned tickets yet" description="Agent figures appear once tickets are assigned and resolved." />;
  }
  return (
    <Table>
      <THead>
        <tr>
          <TH>Agent</TH>
          <TH className="text-right">Active</TH>
          <TH className="text-right">Resolved</TH>
          <TH className="text-right">First response</TH>
          <TH className="text-right">Resolution</TH>
        </tr>
      </THead>
      <TBody>
        {data.agentPerformance.map((a) => (
          <TR key={a.agentId}>
            <TD>
              <span className="flex items-center gap-2.5">
                <Avatar name={a.name} src={a.avatarUrl} className="size-7 text-[0.6875rem]" />
                {a.name}
              </span>
            </TD>
            <TD className="tabular text-right">{a.activeTickets}</TD>
            <TD className="tabular text-right">{a.resolvedLast30Days}</TD>
            <TD className="tabular text-right">{formatMinutes(a.avgFirstResponseMinutes)}</TD>
            <TD className="tabular text-right">{formatMinutes(a.avgResolutionMinutes)}</TD>
          </TR>
        ))}
      </TBody>
    </Table>
  );
}

function RecentTickets() {
  const query = { page: 1, pageSize: 6, sortBy: "updatedAt", sortDirection: "desc" as const };
  const tickets = useQuery({ queryKey: ticketKeys.list(query), queryFn: () => ticketsApi.list(query) });
  if (tickets.isPending) return <Skeleton className="m-5 h-40" />;
  if (tickets.isError) return <ErrorState error={tickets.error} onRetry={() => tickets.refetch()} />;
  if (tickets.data.items.length === 0) return <EmptyState icon={Inbox} title="No tickets yet" description="Customer requests will show up here." />;
  return (
    <ul className="divide-y divide-line">
      {tickets.data.items.map((t) => (
        <li key={t.id}>
          <Link to={`/tickets/${t.id}`} className="flex items-center justify-between gap-4 px-5 py-3 hover:bg-canvas/60">
            <span className="min-w-0">
              <span className="block truncate text-sm font-medium">{t.subject}</span>
              <span className="tabular block text-[0.8125rem] text-ink-muted">
                {t.reference}, {t.customer.name}
              </span>
            </span>
            <span className="flex shrink-0 items-center gap-3">
              <PriorityLabel priority={t.priority} />
              <StatusBadge status={t.status} />
            </span>
          </Link>
        </li>
      ))}
    </ul>
  );
}

function TeamComposition({ data }: { data: OrganizationOverview }) {
  const seatLimit = data.maxAgents;
  const seatPercent = seatLimit ? Math.min(100, Math.round((data.staffSeatsUsed / seatLimit) * 100)) : 0;

  return (
    <div className="p-5">
      <div className="flex items-center gap-6">
        <div className="relative size-32 shrink-0">
          <ResponsiveContainer>
            <PieChart>
              <Pie data={data.membersByRole} dataKey="count" nameKey="role" innerRadius={42} outerRadius={60} paddingAngle={2} stroke="none">
                {data.membersByRole.map((r) => <Cell key={r.role} fill={ROLE_COLORS[r.role] ?? "#a5abc4"} />)}
              </Pie>
              <Tooltip formatter={(value, name) => [value, ROLE_LABELS[String(name) as Role] ?? String(name)]} />
            </PieChart>
          </ResponsiveContainer>
          <div className="pointer-events-none absolute inset-0 flex flex-col items-center justify-center">
            <span className="tabular text-xl font-semibold leading-none">{data.activeMembers}</span>
            <span className="text-xs text-ink-muted">active</span>
          </div>
        </div>
        <ul className="flex-1 space-y-2 text-sm">
          {data.membersByRole.map((r) => (
            <li key={r.role} className="flex items-center justify-between gap-3">
              <span className="flex items-center gap-2 text-ink-muted">
                <span className="size-2.5 rounded-full" style={{ background: ROLE_COLORS[r.role] }} aria-hidden />
                {ROLE_LABELS[r.role] ?? r.role}
              </span>
              <span className="tabular font-medium">{r.count}</span>
            </li>
          ))}
          {data.pendingInvitations > 0 && (
            <li className="flex items-center justify-between gap-3 text-ink-muted">
              <span className="flex items-center gap-2"><CircleDot className="size-2.5" aria-hidden /> Invited</span>
              <span className="tabular font-medium text-ink">{data.pendingInvitations}</span>
            </li>
          )}
        </ul>
      </div>
      <div className="mt-6">
        <div className="mb-1.5 flex justify-between text-sm">
          <span className="text-ink-muted">Team seats on {data.planName ?? "your plan"}</span>
          <span className="tabular font-medium">{data.staffSeatsUsed} / {seatLimit ?? "Unlimited"}</span>
        </div>
        {seatLimit ? (
          <div className="h-2 overflow-hidden rounded-full bg-canvas" role="progressbar" aria-valuenow={seatPercent} aria-valuemin={0} aria-valuemax={100} aria-label="Team seats used">
            <div className={`h-full rounded-full ${seatPercent >= 100 ? "bg-warning" : "bg-brand"}`} style={{ width: `${seatPercent}%` }} />
          </div>
        ) : null}
      </div>
    </div>
  );
}

function RecentActivity({ data }: { data: OrganizationOverview }) {
  if (data.recentActivity.length === 0) {
    return <EmptyState icon={ActivityIcon} title="No activity yet" description="Sign-ins, invitations and setting changes will appear here." />;
  }
  return (
    <ol className="divide-y divide-line">
      {data.recentActivity.map((a) => (
        <li key={a.id} className="flex items-center justify-between gap-4 px-5 py-3 text-sm">
          <span className="min-w-0">
            <span className="font-medium">{a.actorName ?? "Someone"}</span> <span className="text-ink-muted">{describeActivity(a.action)}</span>
            {a.action === "auth.refresh_token_reuse" && <Badge tone="danger" className="ml-2">Security</Badge>}
          </span>
          <time className="shrink-0 text-[0.8125rem] text-ink-subtle" dateTime={a.createdAt}>{formatRelative(a.createdAt)}</time>
        </li>
      ))}
    </ol>
  );
}

// ================================================================ customer

function CustomerHome() {
  useDocumentTitle("Home");
  const { user } = useAuth();
  const query = { page: 1, pageSize: 5, sortBy: "updatedAt", sortDirection: "desc" as const };
  const tickets = useQuery({ queryKey: ticketKeys.list(query), queryFn: () => ticketsApi.list(query) });

  return (
    <>
      <PageHeader
        title={`Welcome, ${user?.firstName}`}
        description={`You're signed in to the ${user?.organizationName} support portal.`}
        actions={<Button asChild><Link to="/tickets/new"><Plus /> New request</Link></Button>}
      />
      <div className="grid gap-6 lg:grid-cols-3">
        <Panel className="lg:col-span-2">
          <PanelHeader title="Your recent requests" actions={<Button asChild variant="ghost" size="sm"><Link to="/tickets">View all</Link></Button>} />
          {tickets.isPending ? (
            <Skeleton className="m-5 h-32" />
          ) : tickets.isError ? (
            <ErrorState error={tickets.error} onRetry={() => tickets.refetch()} />
          ) : tickets.data.items.length === 0 ? (
            <EmptyState
              icon={Inbox}
              title="You have no support requests"
              description="When you contact the support team, your requests and their replies will be listed here."
              action={<Button asChild><Link to="/tickets/new"><Plus /> New request</Link></Button>}
            />
          ) : (
            <ul className="divide-y divide-line">
              {tickets.data.items.map((t) => (
                <li key={t.id}>
                  <Link to={`/tickets/${t.id}`} className="flex items-center justify-between gap-4 px-5 py-3 hover:bg-canvas/60">
                    <span className="min-w-0">
                      <span className="block truncate text-sm font-medium">{t.subject}</span>
                      <span className="tabular block text-[0.8125rem] text-ink-muted">{t.reference}, updated {formatRelative(t.updatedAt ?? t.createdAt)}</span>
                    </span>
                    <StatusBadge status={t.status} />
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </Panel>
        <Panel>
          <PanelHeader title="Your account" />
          <dl className="space-y-3 p-5 text-sm">
            <div>
              <dt className="text-ink-muted">Email</dt>
              <dd className="font-medium">{user?.email}</dd>
            </div>
            <div>
              <dt className="text-ink-muted">Email status</dt>
              <dd>{user?.emailConfirmed ? <Badge tone="success">Verified</Badge> : <Badge tone="warning">Not verified</Badge>}</dd>
            </div>
          </dl>
          <div className="border-t border-line px-5 py-4">
            <Button asChild variant="secondary" size="sm"><Link to="/profile">Manage profile</Link></Button>
          </div>
        </Panel>
      </div>
    </>
  );
}
