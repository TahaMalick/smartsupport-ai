import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Bar, BarChart, CartesianGrid, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis } from "recharts";
import { BarChart3, CheckCircle2, MessagesSquare, Smile, Timer } from "lucide-react";
import { EmptyState, ErrorState, PageHeader, StatTile, TableSkeleton } from "@/components/common";
import { Select } from "@/components/ui/form-controls";
import { Avatar, Badge, Panel, PanelHeader, Skeleton } from "@/components/ui/surface";
import { Table, TBody, TD, TH, THead, TR } from "@/components/ui/table";
import { teamPerformanceApi, teamPerformanceKeys } from "@/features/conversations/api";
import { formatMinutes } from "@/features/tickets/components";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import type { AgentStats } from "@/types/chat";
import { ROLE_LABELS, type Role } from "@/types/models";

const STATUS_TONE = { Online: "success", Away: "warning", Busy: "danger", Offline: "neutral" } as const;

function weightedAverage(agents: AgentStats[], value: (a: AgentStats) => number | undefined, weight: (a: AgentStats) => number) {
  let total = 0;
  let weights = 0;
  for (const a of agents) {
    const v = value(a);
    const w = weight(a);
    if (v != null && w > 0) {
      total += v * w;
      weights += w;
    }
  }
  return weights ? total / weights : undefined;
}

export function TeamPerformancePage() {
  useDocumentTitle("Team performance");
  const [days, setDays] = useState(30);
  const team = useQuery({ queryKey: teamPerformanceKeys.team(days), queryFn: () => teamPerformanceApi.get(days) });
  const agents = team.data?.agents ?? [];

  const resolved = agents.reduce((s, a) => s + a.resolvedInPeriod, 0);
  const chats = agents.reduce((s, a) => s + a.chatsHandled, 0);
  const firstResponse = weightedAverage(agents, (a) => a.avgFirstResponseMinutes, (a) => a.assignedInPeriod);
  const csat = weightedAverage(agents, (a) => a.csatAverage, (a) => a.csatResponses);

  return (
    <>
      <PageHeader
        title="Team performance"
        description="How each admin and agent is doing on tickets and chats."
        actions={
          <Select value={days} onChange={(e) => setDays(Number(e.target.value))} aria-label="Period" className="w-40">
            <option value={7}>Last 7 days</option>
            <option value={30}>Last 30 days</option>
            <option value={90}>Last 90 days</option>
          </Select>
        }
      />

      {team.isError ? (
        <Panel><ErrorState error={team.error} onRetry={() => team.refetch()} /></Panel>
      ) : (
        <>
          <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
            {team.isPending ? (
              Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-[7.25rem] rounded-panel" />)
            ) : (
              <>
                <StatTile label="Tickets resolved" icon={CheckCircle2} value={resolved} hint={`By ${agents.filter((a) => a.resolvedInPeriod > 0).length} people`} />
                <StatTile label="Avg. first response" icon={Timer} value={formatMinutes(firstResponse)} hint="Weighted by tickets handled" />
                <StatTile label="Customer satisfaction" icon={Smile} value={csat != null ? `${csat.toFixed(1)} / 5` : "—"} hint="On tickets each person handled" />
                <StatTile label="Chats handled" icon={MessagesSquare} value={chats} hint="Live conversations assigned" />
              </>
            )}
          </div>

          <Panel className="mt-6">
            <PanelHeader title="Workload and output" description="Active tickets now, and tickets resolved in the period" />
            {team.isPending ? (
              <Skeleton className="m-5 h-64" />
            ) : agents.length === 0 ? (
              <EmptyState icon={BarChart3} title="No team members yet" />
            ) : (
              <div className="h-72 px-2 py-4">
                <ResponsiveContainer>
                  <BarChart data={agents.map((a) => ({ name: a.name.split(" ")[0], Active: a.activeTickets, Resolved: a.resolvedInPeriod }))} margin={{ top: 4, right: 12, left: -16, bottom: 0 }}>
                    <CartesianGrid vertical={false} stroke="#e3e5ee" />
                    <XAxis dataKey="name" tickLine={false} axisLine={false} tick={{ fontSize: 12, fill: "#8a90a6" }} />
                    <YAxis allowDecimals={false} tickLine={false} axisLine={false} tick={{ fontSize: 12, fill: "#8a90a6" }} />
                    <Tooltip cursor={{ fill: "#f5f6fa" }} contentStyle={{ borderRadius: 8, borderColor: "#e3e5ee", fontSize: 13 }} />
                    <Legend iconType="circle" iconSize={8} wrapperStyle={{ fontSize: 13 }} />
                    <Bar dataKey="Active" fill="#d97706" radius={[3, 3, 0, 0]} maxBarSize={28} />
                    <Bar dataKey="Resolved" fill="#0e9f8e" radius={[3, 3, 0, 0]} maxBarSize={28} />
                  </BarChart>
                </ResponsiveContainer>
              </div>
            )}
          </Panel>

          <Panel className="mt-6">
            <PanelHeader title="By person" />
            {team.isPending ? (
              <TableSkeleton columns={8} />
            ) : (
              <Table>
                <THead>
                  <tr>
                    <TH>Member</TH>
                    <TH>Status</TH>
                    <TH className="text-right">Active</TH>
                    <TH className="text-right">Resolved</TH>
                    <TH className="text-right">First response</TH>
                    <TH className="text-right">Resolution</TH>
                    <TH className="text-right">SLA met</TH>
                    <TH className="text-right">CSAT</TH>
                    <TH className="text-right">Chats</TH>
                  </tr>
                </THead>
                <TBody>
                  {agents.map((a) => (
                    <TR key={a.agentId}>
                      <TD>
                        <span className="flex items-center gap-2.5">
                          <Avatar name={a.name} src={a.avatarUrl} className="size-7 text-[0.6875rem]" />
                          <span>
                            <span className="block">{a.name}</span>
                            <span className="block text-xs text-ink-muted">{ROLE_LABELS[a.role as Role] ?? a.role}</span>
                          </span>
                        </span>
                      </TD>
                      <TD><Badge tone={STATUS_TONE[a.status]}>{a.status}</Badge></TD>
                      <TD className="tabular text-right">{a.activeTickets}</TD>
                      <TD className="tabular text-right">{a.resolvedInPeriod}</TD>
                      <TD className="tabular text-right">{formatMinutes(a.avgFirstResponseMinutes)}</TD>
                      <TD className="tabular text-right">{formatMinutes(a.avgResolutionMinutes)}</TD>
                      <TD className="tabular text-right">{a.slaCompliancePercent != null ? `${a.slaCompliancePercent}%` : "—"}</TD>
                      <TD className="tabular text-right">{a.csatAverage != null ? `${a.csatAverage.toFixed(1)} (${a.csatResponses})` : "—"}</TD>
                      <TD className="tabular text-right">{a.chatsHandled}</TD>
                    </TR>
                  ))}
                </TBody>
              </Table>
            )}
          </Panel>
        </>
      )}
    </>
  );
}
