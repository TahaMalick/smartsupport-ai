import { useState } from "react";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link, useNavigate, useSearchParams } from "react-router";
import { toast } from "sonner";
import { ArrowLeft, Hand, MessagesSquare, Search, Ticket, UserRoundCog, X } from "lucide-react";
import { ConfirmDialog, EmptyState, ErrorState, PageHeader } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Dialog } from "@/components/ui/dialog";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Field, Input, Select } from "@/components/ui/form-controls";
import { Avatar, Badge, Panel, Skeleton, type BadgeTone } from "@/components/ui/surface";
import { useAuth } from "@/context/AuthContext";
import { useRealtime } from "@/context/RealtimeContext";
import { ChatThread } from "@/features/conversations/ChatThread";
import { conversationKeys, conversationsApi, type InboxView } from "@/features/conversations/api";
import { directoryApi, directoryKeys } from "@/features/support/api";
import { useDebounce } from "@/hooks/useDebounce";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { CONVERSATION_STATUS_LABELS, type ConversationDetail, type ConversationStatus, type ConversationSummary } from "@/types/chat";
import { TICKET_PRIORITIES, type TicketPriority } from "@/types/tickets";
import { cn } from "@/utils/cn";
import { errorMessage } from "@/utils/errors";
import { formatRelative } from "@/utils/format";

const VIEWS: { id: InboxView; label: string }[] = [
  { id: "waiting", label: "Waiting" },
  { id: "mine", label: "Mine" },
  { id: "open", label: "All open" },
  { id: "bot", label: "With AI" },
  { id: "closed", label: "Closed" },
];

export const STATUS_TONES: Record<ConversationStatus, BadgeTone> = {
  Bot: "brand",
  WaitingForAgent: "warning",
  WithAgent: "success",
  Closed: "neutral",
};

/** Agent inbox: conversation list on the left, the live thread on the right (stacked on mobile). */
export function ConversationsPage() {
  useDocumentTitle("Live chat");
  const [params, setParams] = useSearchParams();
  const selectedId = params.get("id");
  const view = (params.get("view") as InboxView | null) ?? "waiting";
  const [search, setSearch] = useState("");
  const debounced = useDebounce(search);
  const { status } = useRealtime();

  const query = { view, search: debounced, page: 1, pageSize: 50 };
  const list = useQuery({ queryKey: conversationKeys.list(query), queryFn: () => conversationsApi.list(query), placeholderData: keepPreviousData });

  const select = (id: string | null) => {
    const next = new URLSearchParams(params);
    if (id) next.set("id", id);
    else next.delete("id");
    setParams(next);
  };

  return (
    <>
      <PageHeader
        title="Live chat"
        description="Customers waiting for a person, and conversations you're handling."
        actions={
          <span className="flex items-center gap-2 text-sm text-ink-muted">
            <span className={cn("size-2 rounded-full", status === "connected" ? "bg-signal" : "bg-warning")} aria-hidden />
            {status === "connected" ? "Live updates on" : "Reconnecting…"}
          </span>
        }
      />
      <Panel className="grid h-[calc(100vh-14rem)] min-h-[32rem] overflow-hidden lg:grid-cols-[22rem_1fr]">
        <aside className={cn("flex min-h-0 flex-col border-r border-line", selectedId && "hidden lg:flex")}>
          <div role="tablist" aria-label="Inbox views" className="flex gap-1 border-b border-line px-2 pt-2">
            {VIEWS.map((v) => (
              <button
                key={v.id}
                role="tab"
                aria-selected={view === v.id}
                onClick={() => setParams(v.id === "waiting" ? {} : { view: v.id })}
                className={cn(
                  "-mb-px border-b-2 px-2.5 py-2 text-sm font-medium",
                  view === v.id ? "border-brand text-brand" : "border-transparent text-ink-muted hover:text-ink",
                )}
              >
                {v.label}
              </button>
            ))}
          </div>
          <div className="relative border-b border-line p-3">
            <Search className="pointer-events-none absolute left-6 top-1/2 size-4 -translate-y-1/2 text-ink-subtle" aria-hidden />
            <Input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Search customer or topic" aria-label="Search conversations" className="pl-9" />
          </div>
          <div className="min-h-0 flex-1 overflow-y-auto">
            {list.isPending ? (
              <div className="space-y-3 p-4">{Array.from({ length: 5 }).map((_, i) => <Skeleton key={i} className="h-14" />)}</div>
            ) : list.isError ? (
              <ErrorState error={list.error} onRetry={() => list.refetch()} />
            ) : list.data.items.length === 0 ? (
              <EmptyState
                icon={MessagesSquare}
                title={view === "waiting" ? "Nobody is waiting" : "No conversations here"}
                description={
                  view === "waiting"
                    ? "New chats from customers appear here instantly."
                    : view === "bot"
                      ? "Chats the AI assistant is answering appear here. You can take one over at any time."
                      : undefined
                }
              />
            ) : (
              <ul className="divide-y divide-line">
                {list.data.items.map((c) => (
                  <li key={c.id}>
                    <ConversationRow conversation={c} active={c.id === selectedId} onSelect={() => select(c.id)} />
                  </li>
                ))}
              </ul>
            )}
          </div>
        </aside>

        <section className={cn("min-h-0", !selectedId && "hidden lg:block")}>
          {selectedId ? (
            <ChatThread key={selectedId} conversationId={selectedId} header={(d) => <ThreadHeader detail={d} onBack={() => select(null)} />} />
          ) : (
            <EmptyState className="h-full justify-center" icon={MessagesSquare} title="Select a conversation" description="Pick a chat from the list to read and reply." />
          )}
        </section>
      </Panel>
    </>
  );
}

function ConversationRow({ conversation: c, active, onSelect }: { conversation: ConversationSummary; active: boolean; onSelect: () => void }) {
  return (
    <button
      type="button"
      onClick={onSelect}
      aria-current={active || undefined}
      className={cn("flex w-full gap-3 px-4 py-3 text-left transition-colors", active ? "bg-brand-soft" : "hover:bg-canvas/70")}
    >
      <Avatar name={c.customer?.name ?? "Visitor"} src={c.customer?.avatarUrl} />
      <span className="min-w-0 flex-1">
        <span className="flex items-center justify-between gap-2">
          <span className="truncate text-sm font-medium">{c.customer?.name ?? "Website visitor"}</span>
          <span className="shrink-0 text-xs text-ink-subtle">{formatRelative(c.lastMessageAt ?? c.createdAt)}</span>
        </span>
        <span className="block truncate text-[0.8125rem] text-ink-muted">{c.lastMessagePreview ?? c.title}</span>
        <span className="mt-1 flex items-center gap-2">
          <Badge tone={STATUS_TONES[c.status]}>{CONVERSATION_STATUS_LABELS[c.status]}</Badge>
          {c.assignedAgent && <span className="truncate text-xs text-ink-subtle">{c.assignedAgent.name}</span>}
        </span>
      </span>
    </button>
  );
}

function ThreadHeader({ detail, onBack }: { detail: ConversationDetail; onBack: () => void }) {
  const c = detail.conversation;
  const { user } = useAuth();
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const agents = useQuery({ queryKey: directoryKeys.agents, queryFn: directoryApi.agents });
  const [confirmClose, setConfirmClose] = useState(false);
  const [convertOpen, setConvertOpen] = useState(false);

  const apply = (d: ConversationDetail, message: string) => {
    queryClient.setQueryData(conversationKeys.detail(c.id), d);
    void queryClient.invalidateQueries({ queryKey: ["conversations", "list"] });
    toast.success(message);
  };
  const claim = useMutation({ mutationFn: () => conversationsApi.claim(c.id), onSuccess: (d) => apply(d, "You're now handling this chat."), onError: (e) => toast.error(errorMessage(e)) });
  const assign = useMutation({
    mutationFn: (agentId: string | null) => conversationsApi.assign(c.id, agentId),
    onSuccess: (d) => apply(d, d.conversation.assignedAgent ? `Assigned to ${d.conversation.assignedAgent.name}.` : "Returned to the queue."),
    onError: (e) => toast.error(errorMessage(e)),
  });

  const open = c.status !== "Closed";

  return (
    <header className="flex flex-wrap items-center justify-between gap-3 border-b border-line px-4 py-3 sm:px-6">
      <div className="flex min-w-0 items-center gap-3">
        <Button variant="ghost" size="icon" className="lg:hidden" onClick={onBack} aria-label="Back to conversations">
          <ArrowLeft />
        </Button>
        <div className="min-w-0">
          <p className="truncate font-medium">{c.customer?.name ?? "Website visitor"}</p>
          <p className="truncate text-[0.8125rem] text-ink-muted">
            {c.customer?.email} <Badge tone={STATUS_TONES[c.status]} className="ml-1">{CONVERSATION_STATUS_LABELS[c.status]}</Badge>
          </p>
        </div>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        {open && c.assignedAgent?.id !== user?.id && (
          <Button size="sm" onClick={() => claim.mutate()} loading={claim.isPending}>
            <Hand /> {c.assignedAgent ? "Take over" : c.status === "Bot" ? "Take over from AI" : "Claim"}
          </Button>
        )}
        {open && (
          <DropdownMenu>
            <DropdownMenuTrigger asChild>
              <Button variant="secondary" size="sm" loading={assign.isPending}><UserRoundCog /> Assign</Button>
            </DropdownMenuTrigger>
            <DropdownMenuContent>
              <DropdownMenuLabel>Assign to</DropdownMenuLabel>
              {agents.data?.map((a) => (
                <DropdownMenuItem key={a.id} onSelect={() => assign.mutate(a.id)}>
                  <span className={cn("size-2 rounded-full", a.status === "Online" ? "bg-signal" : "bg-line-strong")} aria-hidden />
                  {a.name}
                </DropdownMenuItem>
              ))}
              {c.assignedAgent && <DropdownMenuItem onSelect={() => assign.mutate(null)}>Return to queue</DropdownMenuItem>}
            </DropdownMenuContent>
          </DropdownMenu>
        )}
        {c.ticketId ? (
          <Button asChild variant="secondary" size="sm"><Link to={`/tickets/${c.ticketId}`}><Ticket /> View ticket</Link></Button>
        ) : (
          c.customer && <Button variant="secondary" size="sm" onClick={() => setConvertOpen(true)}><Ticket /> Create ticket</Button>
        )}
        {open && <Button variant="ghost" size="sm" onClick={() => setConfirmClose(true)}><X /> Close</Button>}
      </div>

      <ConfirmDialog
        open={confirmClose}
        onOpenChange={setConfirmClose}
        title="Close this conversation?"
        description="The customer sees that the chat has ended and can start a new one any time."
        confirmLabel="Close conversation"
        tone="primary"
        onConfirm={async () => apply(await conversationsApi.close(c.id), "Conversation closed.")}
      />
      <ConvertDialog
        open={convertOpen}
        onOpenChange={setConvertOpen}
        defaultSubject={c.title ?? "Chat follow-up"}
        onConvert={async (subject, priority) => {
          const ticket = await conversationsApi.convertToTicket(c.id, { subject, priority });
          toast.success(`${ticket.ticket.reference} created from this chat.`);
          void queryClient.invalidateQueries({ queryKey: conversationKeys.detail(c.id) });
          navigate(`/tickets/${ticket.ticket.id}`);
        }}
      />
    </header>
  );
}

function ConvertDialog({
  open,
  onOpenChange,
  defaultSubject,
  onConvert,
}: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  defaultSubject: string;
  onConvert: (subject: string, priority: TicketPriority) => Promise<void>;
}) {
  const [subject, setSubject] = useState(defaultSubject);
  const [priority, setPriority] = useState<TicketPriority>("Medium");
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string | null>(null);

  return (
    <Dialog
      open={open}
      onOpenChange={(o) => { setError(null); onOpenChange(o); }}
      title="Create a ticket from this chat"
      description="The ticket is opened for this customer with the full chat transcript, so nothing gets lost."
      footer={
        <>
          <Button variant="secondary" onClick={() => onOpenChange(false)}>Cancel</Button>
          <Button
            loading={pending}
            disabled={!subject.trim()}
            onClick={async () => {
              setPending(true);
              setError(null);
              try {
                await onConvert(subject.trim(), priority);
                onOpenChange(false);
              } catch (e) {
                setError(errorMessage(e));
              } finally {
                setPending(false);
              }
            }}
          >
            Create ticket
          </Button>
        </>
      }
    >
      <div className="space-y-4">
        {error && <p role="alert" className="rounded-control bg-danger-soft px-3 py-2 text-sm text-danger">{error}</p>}
        <Field label="Subject">{(p) => <Input {...p} value={subject} maxLength={200} onChange={(e) => setSubject(e.target.value)} />}</Field>
        <Field label="Priority">
          {(p) => (
            <Select {...p} value={priority} onChange={(e) => setPriority(e.target.value as TicketPriority)}>
              {TICKET_PRIORITIES.map((x) => <option key={x} value={x}>{x}</option>)}
            </Select>
          )}
        </Field>
      </div>
    </Dialog>
  );
}
