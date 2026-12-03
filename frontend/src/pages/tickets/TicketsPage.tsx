import { useState } from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Link, useNavigate, useSearchParams } from "react-router";
import { Inbox, Plus, Search } from "lucide-react";
import { EmptyState, ErrorState, PageHeader, Pagination, TableSkeleton } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Input, Select } from "@/components/ui/form-controls";
import { Avatar, Panel } from "@/components/ui/surface";
import { Table, TBody, TD, TH, THead, TR } from "@/components/ui/table";
import { useAuth } from "@/context/AuthContext";
import { directoryApi, directoryKeys, taxonomyApi, taxonomyKeys } from "@/features/support/api";
import { ticketKeys, ticketsApi, type TicketQuery } from "@/features/tickets/api";
import { CategoryDot, PriorityLabel, SlaIndicator, StatusBadge, TagChips } from "@/features/tickets/components";
import { useDebounce } from "@/hooks/useDebounce";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { STATUS_LABELS, TICKET_PRIORITIES, TICKET_STATUSES, type TicketPriority, type TicketStatus } from "@/types/tickets";
import { cn } from "@/utils/cn";
import { formatRelative } from "@/utils/format";

type View = "active" | "mine" | "unassigned" | "breached" | "all";

const STAFF_VIEWS: { id: View; label: string }[] = [
  { id: "active", label: "Active" },
  { id: "mine", label: "Assigned to me" },
  { id: "unassigned", label: "Unassigned" },
  { id: "breached", label: "SLA breached" },
  { id: "all", label: "All tickets" },
];

function viewToQuery(view: View): Partial<TicketQuery> {
  switch (view) {
    case "active": return { view: "active" };
    case "mine": return { view: "active", mine: true };
    case "unassigned": return { view: "active", unassigned: true };
    case "breached": return { slaBreached: true };
    default: return {};
  }
}

export function TicketsPage() {
  const { isStaff } = useAuth();
  useDocumentTitle(isStaff ? "Tickets" : "My requests");
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();
  const view = (params.get("view") as View | null) ?? (isStaff ? "active" : "all");

  const [search, setSearch] = useState("");
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState<TicketStatus | "">("");
  const [priority, setPriority] = useState<TicketPriority | "">("");
  const [categoryId, setCategoryId] = useState("");
  const [agentId, setAgentId] = useState("");
  const [sort, setSort] = useState("updatedAt:desc");
  const debounced = useDebounce(search);

  const [sortBy, sortDirection] = sort.split(":") as [string, "asc" | "desc"];
  const query: TicketQuery = {
    ...(isStaff ? viewToQuery(view) : {}),
    ...(status ? { status, view: "" } : {}),
    priority,
    categoryId: categoryId || undefined,
    assignedAgentId: agentId || undefined,
    search: debounced || undefined,
    sortBy,
    sortDirection,
    page,
    pageSize: 25,
  };

  const tickets = useQuery({ queryKey: ticketKeys.list(query), queryFn: () => ticketsApi.list(query), placeholderData: keepPreviousData });
  const categories = useQuery({ queryKey: taxonomyKeys.categories, queryFn: taxonomyApi.categories });
  const agents = useQuery({ queryKey: directoryKeys.agents, queryFn: directoryApi.agents, enabled: isStaff });

  const reset = () => setPage(1);
  const hasFilters = !!(status || priority || categoryId || agentId || debounced);

  return (
    <>
      <PageHeader
        title={isStaff ? "Tickets" : "My requests"}
        description={isStaff ? "Every customer request in your organization." : "Requests you've opened with the support team."}
        actions={
          <Button asChild>
            <Link to="/tickets/new">
              <Plus /> {isStaff ? "New ticket" : "New request"}
            </Link>
          </Button>
        }
      />

      {isStaff && (
        <div role="tablist" aria-label="Ticket views" className="mb-4 flex gap-1 overflow-x-auto border-b border-line">
          {STAFF_VIEWS.map((v) => (
            <button
              key={v.id}
              role="tab"
              aria-selected={view === v.id}
              onClick={() => {
                setParams(v.id === "active" ? {} : { view: v.id });
                reset();
              }}
              className={cn(
                "-mb-px shrink-0 border-b-2 px-3 py-2 text-sm font-medium transition-colors",
                view === v.id ? "border-brand text-brand" : "border-transparent text-ink-muted hover:text-ink",
              )}
            >
              {v.label}
            </button>
          ))}
        </div>
      )}

      <Panel>
        <div className="flex flex-wrap items-center gap-3 border-b border-line p-4">
          <div className="relative min-w-56 flex-1">
            <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-subtle" aria-hidden />
            <Input
              value={search}
              onChange={(e) => {
                setSearch(e.target.value);
                reset();
              }}
              placeholder={isStaff ? "Search subject, number or customer" : "Search your requests"}
              aria-label="Search tickets"
              className="pl-9"
            />
          </div>
          <Select value={status} onChange={(e) => { setStatus(e.target.value as TicketStatus | ""); reset(); }} aria-label="Status" className="w-44">
            <option value="">Any status</option>
            {TICKET_STATUSES.map((s) => <option key={s} value={s}>{STATUS_LABELS[s]}</option>)}
          </Select>
          <Select value={priority} onChange={(e) => { setPriority(e.target.value as TicketPriority | ""); reset(); }} aria-label="Priority" className="w-36">
            <option value="">Any priority</option>
            {TICKET_PRIORITIES.map((p) => <option key={p} value={p}>{p}</option>)}
          </Select>
          <Select value={categoryId} onChange={(e) => { setCategoryId(e.target.value); reset(); }} aria-label="Category" className="w-40">
            <option value="">Any category</option>
            {categories.data?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
          </Select>
          {isStaff && view !== "mine" && view !== "unassigned" && (
            <Select value={agentId} onChange={(e) => { setAgentId(e.target.value); reset(); }} aria-label="Assignee" className="w-44">
              <option value="">Any assignee</option>
              {agents.data?.map((a) => <option key={a.id} value={a.id}>{a.name}</option>)}
            </Select>
          )}
          <Select value={sort} onChange={(e) => setSort(e.target.value)} aria-label="Sort" className="w-44">
            <option value="updatedAt:desc">Recently updated</option>
            <option value="createdAt:desc">Newest first</option>
            <option value="priority:desc">Highest priority</option>
            <option value="due:asc">Due soonest</option>
          </Select>
        </div>

        {tickets.isPending ? (
          <TableSkeleton columns={6} rows={8} />
        ) : tickets.isError ? (
          <ErrorState error={tickets.error} onRetry={() => tickets.refetch()} />
        ) : tickets.data.items.length === 0 ? (
          <EmptyState
            icon={Inbox}
            title={hasFilters ? "No tickets match these filters" : isStaff ? "No tickets in this view" : "You haven't opened any requests"}
            description={
              hasFilters ? "Try clearing a filter or searching for something else." : isStaff ? "New customer requests appear here as they arrive." : "Need help? Open a request and the team will reply here."
            }
            action={
              !hasFilters && !isStaff ? (
                <Button asChild>
                  <Link to="/tickets/new"><Plus /> New request</Link>
                </Button>
              ) : undefined
            }
          />
        ) : (
          <>
            <Table>
              <THead>
                <tr>
                  <TH>Ticket</TH>
                  {isStaff && <TH>Customer</TH>}
                  <TH>Status</TH>
                  <TH>Priority</TH>
                  {isStaff && <TH>Assignee</TH>}
                  <TH>SLA</TH>
                  <TH>Updated</TH>
                </tr>
              </THead>
              <TBody>
                {tickets.data.items.map((t) => (
                  <TR
                    key={t.id}
                    className="cursor-pointer"
                    onClick={() => navigate(`/tickets/${t.id}`)}
                  >
                    <TD className="max-w-md">
                      <Link to={`/tickets/${t.id}`} className="font-medium text-ink hover:text-brand" onClick={(e) => e.stopPropagation()}>
                        {t.subject}
                      </Link>
                      <div className="mt-0.5 flex flex-wrap items-center gap-x-3 gap-y-1 text-[0.8125rem] text-ink-muted">
                        <span className="tabular">{t.reference}</span>
                        <CategoryDot name={t.categoryName} color={t.categoryColor} />
                        <TagChips tags={t.tags} />
                      </div>
                    </TD>
                    {isStaff && (
                      <TD>
                        <p className="text-sm">{t.customer.name}</p>
                        <p className="text-[0.8125rem] text-ink-muted">{t.customer.email}</p>
                      </TD>
                    )}
                    <TD><StatusBadge status={t.status} /></TD>
                    <TD><PriorityLabel priority={t.priority} /></TD>
                    {isStaff && (
                      <TD>
                        {t.assignedAgent ? (
                          <span className="flex items-center gap-2 text-sm">
                            <Avatar name={t.assignedAgent.name} src={t.assignedAgent.avatarUrl} className="size-6 text-[0.625rem]" />
                            {t.assignedAgent.name}
                          </span>
                        ) : (
                          <span className="text-sm text-ink-subtle">Unassigned</span>
                        )}
                      </TD>
                    )}
                    <TD>
                      <SlaIndicator sla={t.sla} dueAt={t.nextDueAt} />
                    </TD>
                    <TD className="whitespace-nowrap text-sm text-ink-muted">{formatRelative(t.updatedAt ?? t.createdAt)}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
            <Pagination
              page={tickets.data.page}
              totalPages={tickets.data.totalPages}
              totalCount={tickets.data.totalCount}
              pageSize={tickets.data.pageSize}
              onPageChange={setPage}
            />
          </>
        )}
      </Panel>
    </>
  );
}
