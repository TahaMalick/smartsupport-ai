import { useState, type ReactNode } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, useNavigate, useParams } from "react-router";
import { toast } from "sonner";
import { Archive, ArchiveRestore, ArrowLeft, Check, History, Lock, MessageSquare, Star, Tags, Trash2 } from "lucide-react";
import { ConfirmDialog, ErrorState } from "@/components/common";
import { Button } from "@/components/ui/button";
import { DropdownMenu, DropdownMenuContent, DropdownMenuLabel, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Field, Select, Textarea } from "@/components/ui/form-controls";
import { Avatar, Badge, Panel, PanelHeader, Skeleton } from "@/components/ui/surface";
import { useAuth } from "@/context/AuthContext";
import { directoryApi, directoryKeys, notificationKeys, taxonomyApi, taxonomyKeys } from "@/features/support/api";
import { checkFiles, ticketKeys, ticketsApi } from "@/features/tickets/api";
import { AttachmentList, FilePicker, PriorityLabel, SlaIndicator, StatusBadge, TagChips } from "@/features/tickets/components";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { ROLES } from "@/types/models";
import { STATUS_LABELS, TICKET_PRIORITIES, TICKET_STATUSES, type TicketDetail, type TicketMessage } from "@/types/tickets";
import { cn } from "@/utils/cn";
import { errorMessage } from "@/utils/errors";
import { formatDateTime, formatRelative } from "@/utils/format";

export function TicketDetailPage() {
  const { id = "" } = useParams();
  const { isStaff } = useAuth();
  const detail = useQuery({ queryKey: ticketKeys.detail(id), queryFn: () => ticketsApi.get(id) });
  useDocumentTitle(detail.data ? `${detail.data.ticket.reference} ${detail.data.ticket.subject}` : "Ticket");

  if (detail.isPending) {
    return (
      <div className="grid gap-6 lg:grid-cols-3">
        <div className="space-y-4 lg:col-span-2">
          <Skeleton className="h-10 w-2/3" />
          <Skeleton className="h-40 rounded-panel" />
          <Skeleton className="h-28 rounded-panel" />
        </div>
        <Skeleton className="h-80 rounded-panel" />
      </div>
    );
  }
  if (detail.isError) {
    return (
      <Panel>
        <ErrorState error={detail.error} onRetry={() => detail.refetch()} />
      </Panel>
    );
  }

  const data = detail.data;
  const t = data.ticket;

  return (
    <>
      <Link to="/tickets" className="mb-4 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> {isStaff ? "All tickets" : "My requests"}
      </Link>

      <header className="mb-6">
        <p className="tabular text-sm text-ink-muted">
          {t.reference}, opened {formatRelative(t.createdAt)}
          {t.isArchived && <Badge className="ml-2">Archived</Badge>}
        </p>
        <h1 className="mt-1 text-2xl font-semibold tracking-tight">{t.subject}</h1>
        <div className="mt-3 flex flex-wrap items-center gap-3">
          <StatusBadge status={t.status} />
          <PriorityLabel priority={t.priority} />
          <SlaIndicator sla={t.sla} dueAt={t.nextDueAt} />
          <TagChips tags={t.tags} />
        </div>
      </header>

      <div className="grid gap-6 lg:grid-cols-3">
        <div className="space-y-4 lg:col-span-2">
          <OriginalRequest data={data} />
          {data.messages.map((m) => (
            <MessageCard key={m.id} ticketId={t.id} message={m} />
          ))}
          {t.status === "Closed" && !isStaff ? (
            <Panel className="px-5 py-4 text-sm text-ink-muted">This request is closed. Open a new request if you need more help.</Panel>
          ) : (
            <Composer ticketId={t.id} />
          )}
          {!isStaff && (t.status === "Resolved" || t.status === "Closed") && <FeedbackCard data={data} />}
        </div>

        <aside className="space-y-4">
          {isStaff ? <StaffProperties data={data} /> : <CustomerSummaryPanel data={data} />}
          {isStaff && <HistoryPanel ticketId={t.id} />}
        </aside>
      </div>
    </>
  );
}

// ---------------------------------------------------------------- thread

function OriginalRequest({ data }: { data: TicketDetail }) {
  const t = data.ticket;
  return (
    <Panel className="p-5">
      <div className="mb-3 flex items-center gap-3">
        <Avatar name={t.customer.name} src={t.customer.avatarUrl} />
        <div>
          <p className="text-sm font-medium">{t.customer.name}</p>
          <p className="text-[0.8125rem] text-ink-muted">{formatDateTime(t.createdAt)}</p>
        </div>
      </div>
      <p className="whitespace-pre-wrap leading-relaxed">{data.description}</p>
      <AttachmentList ticketId={t.id} attachments={data.attachments} />
    </Panel>
  );
}

function MessageCard({ ticketId, message: m }: { ticketId: string; message: TicketMessage }) {
  const fromCustomer = m.authorType === "Customer";
  return (
    <Panel className={cn("p-5", m.isInternalNote && "border-warning/30 bg-warning-soft", !fromCustomer && !m.isInternalNote && "border-brand/20")}>
      <div className="mb-3 flex items-center justify-between gap-3">
        <div className="flex items-center gap-3">
          <Avatar name={m.author?.name ?? "System"} src={m.author?.avatarUrl} />
          <div>
            <p className="flex items-center gap-2 text-sm font-medium">
              {m.author?.name ?? "System"}
              {!fromCustomer && !m.isInternalNote && <Badge tone="brand">Support team</Badge>}
              {m.isInternalNote && (
                <Badge tone="warning">
                  <Lock className="size-3" aria-hidden /> Internal note
                </Badge>
              )}
            </p>
            <p className="text-[0.8125rem] text-ink-muted">{formatDateTime(m.createdAt)}</p>
          </div>
        </div>
      </div>
      <p className="whitespace-pre-wrap leading-relaxed">{m.body}</p>
      <AttachmentList ticketId={ticketId} attachments={m.attachments} />
    </Panel>
  );
}

function Composer({ ticketId }: { ticketId: string }) {
  const { isStaff } = useAuth();
  const queryClient = useQueryClient();
  const [mode, setMode] = useState<"reply" | "note">("reply");
  const [body, setBody] = useState("");
  const [files, setFiles] = useState<File[]>([]);
  const [error, setError] = useState<string | null>(null);

  const send = useMutation({
    mutationFn: () => ticketsApi.reply(ticketId, body.trim(), mode === "note", files),
    onSuccess: (updated) => {
      queryClient.setQueryData(ticketKeys.detail(ticketId), updated);
      void queryClient.invalidateQueries({ queryKey: ticketKeys.all });
      void queryClient.invalidateQueries({ queryKey: notificationKeys.all });
      setBody("");
      setFiles([]);
      toast.success(mode === "note" ? "Note added." : "Reply sent.");
    },
    onError: (e) => setError(errorMessage(e)),
  });

  const submit = () => {
    setError(null);
    if (!body.trim()) return setError("Write a message first.");
    const fileError = checkFiles(files);
    if (fileError) return setError(fileError);
    send.mutate();
  };

  return (
    <Panel className={cn(mode === "note" && "border-warning/40")}>
      {isStaff && (
        <div role="tablist" aria-label="Message type" className="flex gap-1 border-b border-line px-3 pt-2">
          {(["reply", "note"] as const).map((m) => (
            <button
              key={m}
              role="tab"
              aria-selected={mode === m}
              onClick={() => setMode(m)}
              className={cn(
                "-mb-px flex items-center gap-1.5 border-b-2 px-3 py-2 text-sm font-medium",
                mode === m ? (m === "note" ? "border-warning text-warning" : "border-brand text-brand") : "border-transparent text-ink-muted hover:text-ink",
              )}
            >
              {m === "reply" ? <MessageSquare className="size-4" aria-hidden /> : <Lock className="size-4" aria-hidden />}
              {m === "reply" ? "Reply to customer" : "Internal note"}
            </button>
          ))}
        </div>
      )}
      <div className="p-4">
        <Textarea
          value={body}
          onChange={(e) => setBody(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === "Enter" && (e.ctrlKey || e.metaKey)) submit();
          }}
          rows={4}
          aria-label={mode === "note" ? "Internal note" : "Reply"}
          placeholder={mode === "note" ? "Only your team can see this note." : isStaff ? "Write your reply to the customer…" : "Add a reply…"}
          className={cn(mode === "note" && "bg-warning-soft/40")}
        />
        {error && <p role="alert" className="mt-2 text-sm text-danger">{error}</p>}
        <div className="mt-3 flex flex-wrap items-center justify-between gap-3">
          <FilePicker files={files} onChange={setFiles} disabled={send.isPending} />
          <div className="flex items-center gap-3">
            <span className="hidden text-xs text-ink-subtle sm:inline">Ctrl + Enter to send</span>
            <Button onClick={submit} loading={send.isPending} variant={mode === "note" ? "secondary" : "primary"}>
              {mode === "note" ? "Add note" : "Send reply"}
            </Button>
          </div>
        </div>
      </div>
    </Panel>
  );
}

// ---------------------------------------------------------------- side panels

function StaffProperties({ data }: { data: TicketDetail }) {
  const t = data.ticket;
  const { hasRole } = useAuth();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const categories = useQuery({ queryKey: taxonomyKeys.categories, queryFn: taxonomyApi.categories });
  const tags = useQuery({ queryKey: taxonomyKeys.tags, queryFn: taxonomyApi.tags });
  const agents = useQuery({ queryKey: directoryKeys.agents, queryFn: directoryApi.agents });
  const [confirmDelete, setConfirmDelete] = useState(false);

  const apply = (updated: TicketDetail, message: string) => {
    queryClient.setQueryData(ticketKeys.detail(t.id), updated);
    void queryClient.invalidateQueries({ queryKey: ticketKeys.all });
    void queryClient.invalidateQueries({ queryKey: ticketKeys.history(t.id) });
    toast.success(message);
  };
  const onError = (e: unknown) => toast.error(errorMessage(e));

  const update = useMutation({
    mutationFn: (patch: Partial<{ status: TicketDetail["ticket"]["status"]; priority: TicketDetail["ticket"]["priority"]; categoryId: string | null }>) =>
      ticketsApi.update(t.id, {
        subject: t.subject,
        status: patch.status ?? t.status,
        priority: patch.priority ?? t.priority,
        categoryId: patch.categoryId !== undefined ? patch.categoryId : t.categoryId ?? null,
      }),
    onSuccess: (u) => apply(u, "Ticket updated."),
    onError,
  });
  const assign = useMutation({
    mutationFn: (agentId: string | null) => ticketsApi.assign(t.id, agentId),
    onSuccess: (u) => apply(u, u.ticket.assignedAgent ? `Assigned to ${u.ticket.assignedAgent.name}.` : "Ticket unassigned."),
    onError,
  });
  const setTags = useMutation({
    mutationFn: (ids: string[]) => ticketsApi.setTags(t.id, ids),
    onSuccess: (u) => apply(u, "Tags updated."),
    onError,
  });
  const archive = useMutation({
    mutationFn: () => ticketsApi.archive(t.id, !t.isArchived),
    onSuccess: (u) => apply(u, u.ticket.isArchived ? "Ticket archived." : "Ticket restored."),
    onError,
  });

  const selectedTags = new Set(t.tags.map((x) => x.id));
  const busy = update.isPending || assign.isPending;

  return (
    <Panel>
      <PanelHeader title="Details" />
      <div className="space-y-4 p-5">
        <Field label="Status">
          {(p) => (
            <Select {...p} value={t.status} disabled={busy} onChange={(e) => update.mutate({ status: e.target.value as typeof t.status })}>
              {TICKET_STATUSES.map((s) => <option key={s} value={s}>{STATUS_LABELS[s]}</option>)}
            </Select>
          )}
        </Field>
        <Field label="Priority" hint="Changing priority recalculates SLA targets that are still open.">
          {(p) => (
            <Select {...p} value={t.priority} disabled={busy} onChange={(e) => update.mutate({ priority: e.target.value as typeof t.priority })}>
              {TICKET_PRIORITIES.map((x) => <option key={x} value={x}>{x}</option>)}
            </Select>
          )}
        </Field>
        <Field label="Assignee">
          {(p) => (
            <Select {...p} value={t.assignedAgent?.id ?? ""} disabled={busy} onChange={(e) => assign.mutate(e.target.value || null)}>
              <option value="">Unassigned</option>
              {agents.data?.map((a) => (
                <option key={a.id} value={a.id}>
                  {a.name} ({a.activeTickets} active{a.status === "Online" ? ", online" : ""})
                </option>
              ))}
            </Select>
          )}
        </Field>
        <Field label="Category">
          {(p) => (
            <Select {...p} value={t.categoryId ?? ""} disabled={busy} onChange={(e) => update.mutate({ categoryId: e.target.value || null })}>
              <option value="">No category</option>
              {categories.data?.map((c) => <option key={c.id} value={c.id}>{c.name}</option>)}
            </Select>
          )}
        </Field>
        <div>
          <p className="mb-1.5 text-sm font-medium">Tags</p>
          <div className="flex flex-wrap items-center gap-2">
            <TagChips tags={t.tags} />
            <DropdownMenu>
              <DropdownMenuTrigger asChild>
                <Button variant="ghost" size="sm" loading={setTags.isPending}>
                  <Tags /> Edit tags
                </Button>
              </DropdownMenuTrigger>
              <DropdownMenuContent align="start" className="max-h-72 overflow-y-auto">
                <DropdownMenuLabel>Choose tags</DropdownMenuLabel>
                {tags.data?.length === 0 && <p className="px-2.5 py-2 text-sm text-ink-muted">No tags yet. Admins can add them in Settings.</p>}
                {tags.data?.map((tag) => {
                  const checked = selectedTags.has(tag.id);
                  return (
                    <button
                      key={tag.id}
                      type="button"
                      role="menuitemcheckbox"
                      aria-checked={checked}
                      onClick={() => {
                        const next = new Set(selectedTags);
                        if (checked) next.delete(tag.id);
                        else next.add(tag.id);
                        setTags.mutate([...next]);
                      }}
                      className="flex w-full items-center gap-2 rounded-md px-2.5 py-2 text-left text-sm hover:bg-canvas"
                    >
                      <span className={cn("flex size-4 items-center justify-center rounded border", checked ? "border-brand bg-brand text-white" : "border-line-strong")}>
                        {checked && <Check className="size-3" />}
                      </span>
                      #{tag.name}
                    </button>
                  );
                })}
              </DropdownMenuContent>
            </DropdownMenu>
          </div>
        </div>
      </div>

      <dl className="space-y-2 border-t border-line px-5 py-4 text-sm">
        <Row label="Customer" value={<span className="text-right">{t.customer.name}<br /><span className="text-ink-muted">{t.customer.email}</span></span>} />
        <Row label="First response due" value={formatDateTime(t.firstResponseDueAt)} />
        <Row label="First response" value={formatDateTime(data.firstRespondedAt)} />
        <Row label="Resolution due" value={formatDateTime(t.resolutionDueAt)} />
        {data.resolvedAt && <Row label="Resolved" value={formatDateTime(data.resolvedAt)} />}
        <Row label="Channel" value={t.channel} />
        {data.feedback && <Row label="Customer rating" value={`${data.feedback.rating} / 5`} />}
      </dl>

      <div className="flex flex-wrap gap-2 border-t border-line px-5 py-4">
        <Button variant="secondary" size="sm" onClick={() => archive.mutate()} loading={archive.isPending}>
          {t.isArchived ? <ArchiveRestore /> : <Archive />} {t.isArchived ? "Restore" : "Archive"}
        </Button>
        {hasRole(ROLES.BusinessAdmin) && (
          <Button variant="ghost" size="sm" className="text-danger hover:text-danger" onClick={() => setConfirmDelete(true)}>
            <Trash2 /> Delete
          </Button>
        )}
      </div>

      <ConfirmDialog
        open={confirmDelete}
        onOpenChange={setConfirmDelete}
        title={`Delete ${t.reference}?`}
        description="The ticket disappears from every list and report. This is recorded in the audit log."
        confirmLabel="Delete ticket"
        onConfirm={async () => {
          await ticketsApi.remove(t.id);
          toast.success("Ticket deleted.");
          void queryClient.invalidateQueries({ queryKey: ticketKeys.all });
          navigate("/tickets", { replace: true });
        }}
      />
    </Panel>
  );
}

function Row({ label, value }: { label: string; value: ReactNode }) {
  return (
    <div className="flex justify-between gap-4">
      <dt className="text-ink-muted">{label}</dt>
      <dd className="font-medium">{value}</dd>
    </div>
  );
}

function CustomerSummaryPanel({ data }: { data: TicketDetail }) {
  const t = data.ticket;
  const queryClient = useQueryClient();
  const [confirm, setConfirm] = useState(false);
  return (
    <Panel>
      <PanelHeader title="Request details" />
      <dl className="space-y-2 px-5 py-4 text-sm">
        <Row label="Status" value={STATUS_LABELS[t.status]} />
        <Row label="Priority" value={t.priority} />
        <Row label="Category" value={t.categoryName ?? "—"} />
        <Row label="Handled by" value={t.assignedAgent?.name ?? "Waiting for an agent"} />
        <Row label="Last update" value={formatRelative(t.updatedAt ?? t.createdAt)} />
      </dl>
      {t.status !== "Closed" && (
        <div className="border-t border-line px-5 py-4">
          <Button variant="secondary" size="sm" onClick={() => setConfirm(true)}>
            <Check /> Close this request
          </Button>
        </div>
      )}
      <ConfirmDialog
        open={confirm}
        onOpenChange={setConfirm}
        title="Close this request?"
        description="Close it if your problem is solved. You can always open a new request later."
        confirmLabel="Close request"
        tone="primary"
        onConfirm={async () => {
          const updated = await ticketsApi.close(t.id);
          queryClient.setQueryData(ticketKeys.detail(t.id), updated);
          void queryClient.invalidateQueries({ queryKey: ticketKeys.all });
          toast.success("Request closed.");
        }}
      />
    </Panel>
  );
}

function FeedbackCard({ data }: { data: TicketDetail }) {
  const queryClient = useQueryClient();
  const [rating, setRating] = useState(data.feedback?.rating ?? 0);
  const [comment, setComment] = useState(data.feedback?.comment ?? "");
  const submit = useMutation({
    mutationFn: () => ticketsApi.feedback(data.ticket.id, rating, comment || undefined),
    onSuccess: (u) => {
      queryClient.setQueryData(ticketKeys.detail(data.ticket.id), u);
      toast.success("Thanks for your feedback.");
    },
    onError: (e) => toast.error(errorMessage(e)),
  });

  return (
    <Panel className="p-5">
      <p className="font-medium">{data.feedback ? "Your rating" : "How did we do?"}</p>
      <p className="text-sm text-ink-muted">Your rating helps the team improve.</p>
      <div className="mt-3 flex gap-1" role="radiogroup" aria-label="Rating">
        {[1, 2, 3, 4, 5].map((n) => (
          <button
            key={n}
            type="button"
            role="radio"
            aria-checked={rating === n}
            aria-label={`${n} star${n > 1 ? "s" : ""}`}
            onClick={() => setRating(n)}
            className="rounded-md p-1 hover:bg-canvas"
          >
            <Star className={cn("size-6", n <= rating ? "fill-warning text-warning" : "text-line-strong")} />
          </button>
        ))}
      </div>
      <Textarea className="mt-3" rows={2} value={comment} onChange={(e) => setComment(e.target.value)} placeholder="Anything we could do better? (optional)" maxLength={2000} />
      <Button className="mt-3" size="sm" disabled={rating === 0} loading={submit.isPending} onClick={() => submit.mutate()}>
        {data.feedback ? "Update rating" : "Submit rating"}
      </Button>
    </Panel>
  );
}

const HISTORY_ACTIONS: Record<string, string> = {
  created: "created the ticket",
  assigned: "assigned the ticket",
  unassigned: "removed the assignee",
  status_changed: "changed the status",
  updated: "updated",
  archived: "archived the ticket",
  unarchived: "restored the ticket",
  rated: "rated the support",
};

function HistoryPanel({ ticketId }: { ticketId: string }) {
  const [open, setOpen] = useState(false);
  const history = useQuery({ queryKey: ticketKeys.history(ticketId), queryFn: () => ticketsApi.history(ticketId), enabled: open });

  return (
    <Panel>
      <button
        type="button"
        onClick={() => setOpen((o) => !o)}
        aria-expanded={open}
        className="flex w-full items-center justify-between px-5 py-4 text-left text-[0.9375rem] font-semibold"
      >
        <span className="flex items-center gap-2"><History className="size-4 text-ink-subtle" aria-hidden /> History</span>
        <span className="text-sm font-normal text-ink-muted">{open ? "Hide" : "Show"}</span>
      </button>
      {open && (
        <div className="border-t border-line px-5 py-3">
          {history.isPending ? (
            <Skeleton className="h-20" />
          ) : history.isError ? (
            <p className="text-sm text-danger">{errorMessage(history.error)}</p>
          ) : (
            <ol className="space-y-3">
              {history.data.map((h) => (
                <li key={h.id} className="text-sm">
                  <span className="font-medium">{h.actorName ?? "Someone"}</span>{" "}
                  <span className="text-ink-muted">{HISTORY_ACTIONS[h.action] ?? h.action}</span>
                  {h.field && h.action !== "assigned" && h.action !== "status_changed" && <span className="text-ink-muted"> {h.field}</span>}
                  {h.newValue && (
                    <span className="text-ink-muted">
                      {h.oldValue ? <> from <span className="text-ink">{h.oldValue}</span></> : null} to <span className="text-ink">{h.newValue}</span>
                    </span>
                  )}
                  <span className="block text-xs text-ink-subtle">{formatDateTime(h.createdAt)}</span>
                </li>
              ))}
            </ol>
          )}
        </div>
      )}
    </Panel>
  );
}
