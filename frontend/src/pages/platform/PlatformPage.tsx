import { useState } from "react";
import { keepPreviousData, useQuery, useQueryClient } from "@tanstack/react-query";
import { toast } from "sonner";
import { Building2, Coins, Search, Ticket, Users } from "lucide-react";
import { ConfirmDialog, EmptyState, ErrorState, PageHeader, Pagination, StatTile, TableSkeleton } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Field, Input, Select, Textarea } from "@/components/ui/form-controls";
import { Badge, Panel, Skeleton } from "@/components/ui/surface";
import { Table, TBody, TD, TH, THead, TR } from "@/components/ui/table";
import { platformApi, platformKeys, type PlatformOrgQuery } from "@/features/platform/api";
import { useDebounce } from "@/hooks/useDebounce";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import type { OrganizationStatus, PlatformOrganization } from "@/types/models";
import { formatDate, formatNumber } from "@/utils/format";

/** Super Admin console: platform totals and tenant management. */
export function PlatformPage() {
  useDocumentTitle("Organizations");
  const queryClient = useQueryClient();
  const stats = useQuery({ queryKey: platformKeys.stats, queryFn: platformApi.stats });

  const [search, setSearch] = useState("");
  const [query, setQuery] = useState<PlatformOrgQuery>({ page: 1, pageSize: 20, status: "" });
  const debounced = useDebounce(search);
  const effective = { ...query, search: debounced || undefined };
  const orgs = useQuery({ queryKey: platformKeys.organizations(effective), queryFn: () => platformApi.organizations(effective), placeholderData: keepPreviousData });

  const [target, setTarget] = useState<PlatformOrganization | null>(null);
  const [reason, setReason] = useState("");
  const nextStatus: OrganizationStatus = target?.status === "Active" ? "Suspended" : "Active";

  return (
    <>
      <PageHeader title="Organizations" description="Every tenant on the platform, with plan and usage." />

      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {stats.isPending ? (
          Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-[7.25rem] rounded-panel" />)
        ) : stats.isError ? (
          <Panel className="sm:col-span-2 xl:col-span-4"><ErrorState error={stats.error} onRetry={() => stats.refetch()} /></Panel>
        ) : (
          <>
            <StatTile label="Organizations" icon={Building2} value={formatNumber(stats.data.organizations)} hint={`${formatNumber(stats.data.activeOrganizations)} active`} />
            <StatTile label="Users" icon={Users} value={formatNumber(stats.data.users)} hint="Across all organizations" />
            <StatTile label="Tickets" icon={Ticket} value={formatNumber(stats.data.tickets)} hint={`${formatNumber(stats.data.conversations)} chat conversations`} />
            <StatTile label="AI tokens this month" icon={Coins} value={formatNumber(stats.data.aiTokensThisMonth)} hint="Chat, embeddings and analysis" />
          </>
        )}
      </div>

      <Panel className="mt-6">
        <div className="flex flex-wrap items-center gap-3 border-b border-line p-4">
          <div className="relative min-w-56 flex-1">
            <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-subtle" aria-hidden />
            <Input
              value={search}
              onChange={(e) => {
                setSearch(e.target.value);
                setQuery((q) => ({ ...q, page: 1 }));
              }}
              placeholder="Search by name or portal address"
              aria-label="Search organizations"
              className="pl-9"
            />
          </div>
          <Select
            value={query.status}
            onChange={(e) => setQuery((q) => ({ ...q, status: e.target.value as OrganizationStatus | "", page: 1 }))}
            aria-label="Filter by status"
            className="w-40"
          >
            <option value="">All statuses</option>
            <option value="Active">Active</option>
            <option value="Suspended">Suspended</option>
          </Select>
        </div>

        {orgs.isPending ? (
          <TableSkeleton columns={6} />
        ) : orgs.isError ? (
          <ErrorState error={orgs.error} onRetry={() => orgs.refetch()} />
        ) : orgs.data.items.length === 0 ? (
          <EmptyState icon={Building2} title="No organizations match" description="Try a different search or status." />
        ) : (
          <>
            <Table>
              <THead>
                <tr>
                  <TH>Organization</TH>
                  <TH>Plan</TH>
                  <TH className="text-right">Users</TH>
                  <TH className="text-right">Tickets</TH>
                  <TH>Created</TH>
                  <TH>Status</TH>
                  <TH><span className="sr-only">Actions</span></TH>
                </tr>
              </THead>
              <TBody>
                {orgs.data.items.map((o) => (
                  <TR key={o.id}>
                    <TD>
                      <p className="font-medium">{o.name}</p>
                      <p className="text-[0.8125rem] text-ink-muted">/portal/{o.slug}</p>
                    </TD>
                    <TD>{o.planName ?? "—"}</TD>
                    <TD className="tabular text-right">{formatNumber(o.userCount)}</TD>
                    <TD className="tabular text-right">{formatNumber(o.ticketCount)}</TD>
                    <TD className="text-ink-muted">{formatDate(o.createdAt)}</TD>
                    <TD>{o.status === "Active" ? <Badge tone="success">Active</Badge> : <Badge tone="danger">Suspended</Badge>}</TD>
                    <TD className="text-right">
                      <Button variant={o.status === "Active" ? "ghost" : "secondary"} size="sm" onClick={() => { setReason(""); setTarget(o); }}>
                        {o.status === "Active" ? "Suspend" : "Reactivate"}
                      </Button>
                    </TD>
                  </TR>
                ))}
              </TBody>
            </Table>
            <Pagination
              page={orgs.data.page}
              totalPages={orgs.data.totalPages}
              totalCount={orgs.data.totalCount}
              pageSize={orgs.data.pageSize}
              onPageChange={(page) => setQuery((q) => ({ ...q, page }))}
            />
          </>
        )}
      </Panel>

      <ConfirmDialog
        open={!!target}
        onOpenChange={(o) => !o && setTarget(null)}
        title={nextStatus === "Suspended" ? `Suspend ${target?.name}?` : `Reactivate ${target?.name}?`}
        description={
          nextStatus === "Suspended"
            ? "All of its users are signed out immediately and can't sign in until the organization is reactivated. No data is deleted."
            : "Its users will be able to sign in again."
        }
        confirmLabel={nextStatus === "Suspended" ? "Suspend organization" : "Reactivate organization"}
        tone={nextStatus === "Suspended" ? "danger" : "primary"}
        onConfirm={async () => {
          if (!target) return;
          await platformApi.setStatus(target.id, nextStatus, reason || undefined);
          toast.success(nextStatus === "Suspended" ? `${target.name} suspended.` : `${target.name} reactivated.`);
          void queryClient.invalidateQueries({ queryKey: platformKeys.all });
        }}
      >
        <Field label="Reason (recorded in the audit log)">
          {(p) => <Textarea {...p} rows={2} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />}
        </Field>
      </ConfirmDialog>
    </>
  );
}
