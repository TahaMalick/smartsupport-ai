import { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useSearchParams } from "react-router";
import { ArrowLeft, MessageCirclePlus, MessagesSquare, UserRound } from "lucide-react";
import { EmptyState, ErrorState, FormAlert, PageHeader } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Textarea } from "@/components/ui/form-controls";
import { Badge, Panel, Skeleton } from "@/components/ui/surface";
import { useAuth } from "@/context/AuthContext";
import { ChatThread } from "@/features/conversations/ChatThread";
import { conversationKeys, conversationsApi } from "@/features/conversations/api";
import { aiApi, aiKeys } from "@/features/knowledge/api";
import { DevelopmentMockNotice } from "@/features/knowledge/components";
import type { ConversationDetail } from "@/types/chat";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { CONVERSATION_STATUS_LABELS } from "@/types/chat";
import { cn } from "@/utils/cn";
import { errorMessage } from "@/utils/errors";
import { formatRelative } from "@/utils/format";
import { STATUS_TONES } from "./ConversationsPage";

/** Customer side of live chat: start a conversation and follow it in real time. */
export function CustomerChatPage() {
  useDocumentTitle("Chat with us");
  const { user } = useAuth();
  const queryClient = useQueryClient();
  const [params, setParams] = useSearchParams();
  const selectedId = params.get("id");
  const [message, setMessage] = useState("");
  const aiStatus = useQuery({ queryKey: aiKeys.status, queryFn: aiApi.status, staleTime: 5 * 60_000 });
  const botOn = aiStatus.data?.chatbotEnabled ?? false;
  const assistantName = aiStatus.data?.assistantName ?? "our assistant";

  const handoff = useMutation({
    mutationFn: (id: string) => conversationsApi.handoff(id, "The customer asked for a person."),
    onSuccess: (d) => {
      queryClient.setQueryData(conversationKeys.detail(d.conversation.id), d);
      void queryClient.invalidateQueries({ queryKey: ["conversations", "list"] });
    },
  });

  const headline = (d: ConversationDetail) =>
    d.conversation.assignedAgent
      ? `Chatting with ${d.conversation.assignedAgent.name}`
      : d.conversation.status === "Bot"
        ? `Chatting with ${assistantName}`
        : d.conversation.status === "Closed"
          ? d.conversation.title ?? "Conversation"
          : "Waiting for the next available agent";

  const query = { page: 1, pageSize: 30 };
  const list = useQuery({ queryKey: conversationKeys.list(query), queryFn: () => conversationsApi.list(query) });
  const active = list.data?.items.find((c) => c.status !== "Closed");

  const start = useMutation({
    mutationFn: () => conversationsApi.start(message.trim()),
    onSuccess: (d) => {
      queryClient.setQueryData(conversationKeys.detail(d.conversation.id), d);
      void queryClient.invalidateQueries({ queryKey: ["conversations", "list"] });
      setMessage("");
      setParams({ id: d.conversation.id });
    },
  });

  return (
    <>
      <PageHeader title="Chat with us" description={`Talk to the ${user?.organizationName} team in real time.`} />
      <div className="grid gap-6 lg:grid-cols-[20rem_1fr]">
        <Panel className={cn("h-fit", selectedId && "hidden lg:block")}>
          <div className="border-b border-line p-4">
            {active && !selectedId ? (
              <Button className="w-full" onClick={() => setParams({ id: active.id })}>
                <MessagesSquare /> Continue your open chat
              </Button>
            ) : (
              <Button className="w-full" variant="secondary" onClick={() => setParams({})}>
                <MessageCirclePlus /> New chat
              </Button>
            )}
          </div>
          {list.isPending ? (
            <div className="space-y-2 p-4"><Skeleton className="h-12" /><Skeleton className="h-12" /></div>
          ) : list.isError ? (
            <ErrorState error={list.error} onRetry={() => list.refetch()} />
          ) : list.data.items.length === 0 ? (
            <p className="p-4 text-sm text-ink-muted">Your past chats will be listed here.</p>
          ) : (
            <ul className="divide-y divide-line">
              {list.data.items.map((c) => (
                <li key={c.id}>
                  <button
                    type="button"
                    onClick={() => setParams({ id: c.id })}
                    className={cn("w-full px-4 py-3 text-left", c.id === selectedId ? "bg-brand-soft" : "hover:bg-canvas/70")}
                  >
                    <span className="block truncate text-sm font-medium">{c.title ?? "Conversation"}</span>
                    <span className="mt-1 flex items-center justify-between gap-2">
                      <Badge tone={STATUS_TONES[c.status]}>{CONVERSATION_STATUS_LABELS[c.status]}</Badge>
                      <span className="text-xs text-ink-subtle">{formatRelative(c.lastMessageAt ?? c.createdAt)}</span>
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </Panel>

        <Panel className="h-[calc(100vh-14rem)] min-h-[28rem] overflow-hidden">
          {selectedId ? (
            <ChatThread
              key={selectedId}
              conversationId={selectedId}
              header={(d) => (
                <header className="flex items-center gap-3 border-b border-line px-4 py-3">
                  <Button variant="ghost" size="icon" className="lg:hidden" onClick={() => setParams({})} aria-label="Back">
                    <ArrowLeft />
                  </Button>
                  <div className="min-w-0 flex-1">
                    <p className="truncate font-medium">{headline(d)}</p>
                    <p className="flex items-center gap-2 text-[0.8125rem] text-ink-muted">
                      {CONVERSATION_STATUS_LABELS[d.conversation.status]}
                      {d.conversation.status === "Bot" && aiStatus.data?.isDevelopmentMock && <DevelopmentMockNotice />}
                    </p>
                  </div>
                  {d.conversation.status === "Bot" && (
                    <Button variant="secondary" size="sm" loading={handoff.isPending} onClick={() => handoff.mutate(d.conversation.id)}>
                      {!handoff.isPending && <UserRound />} Talk to a person
                    </Button>
                  )}
                  {d.conversation.status !== "Closed" && (
                    <Button
                      variant="ghost"
                      size="sm"
                      onClick={async () => {
                        const closed = await conversationsApi.close(d.conversation.id);
                        queryClient.setQueryData(conversationKeys.detail(d.conversation.id), closed);
                        void queryClient.invalidateQueries({ queryKey: ["conversations", "list"] });
                      }}
                    >
                      End chat
                    </Button>
                  )}
                </header>
              )}
            />
          ) : (
            <div className="flex h-full flex-col justify-center p-6 sm:p-10">
              <EmptyState
                icon={MessagesSquare}
                title="How can we help?"
                description={
                  botOn
                    ? aiStatus.data?.greeting ??
                      `${assistantName} answers right away from our help articles. You can ask for a person at any time.`
                    : "Send a message and an agent will join you as soon as possible."
                }
              />
              <form
                className="mx-auto mt-2 w-full max-w-lg space-y-3"
                onSubmit={(e) => {
                  e.preventDefault();
                  if (message.trim()) start.mutate();
                }}
              >
                <FormAlert message={start.isError ? errorMessage(start.error) : null} />
                <Textarea value={message} onChange={(e) => setMessage(e.target.value)} rows={3} maxLength={4000} placeholder="Describe what you need help with…" aria-label="Your message" />
                <Button type="submit" className="w-full" loading={start.isPending} disabled={!message.trim()}>
                  Start chat
                </Button>
              </form>
            </div>
          )}
        </Panel>
      </div>
    </>
  );
}
