import { useEffect, useRef, useState, type ReactNode } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Send, Sparkles, ThumbsDown, ThumbsUp } from "lucide-react";
import { ErrorState } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Avatar, Skeleton } from "@/components/ui/surface";
import { useAuth } from "@/context/AuthContext";
import { useRealtime, useRealtimeEvent } from "@/context/RealtimeContext";
import type { ChatMessage, ConversationDetail, TypingEvent } from "@/types/chat";
import { cn } from "@/utils/cn";
import { errorMessage } from "@/utils/errors";
import { aiApi, aiKeys } from "@/features/knowledge/api";
import { AnswerText, CitationList, DevelopmentMockNotice } from "@/features/knowledge/components";
import { conversationKeys, conversationsApi } from "./api";

const timeFormatter = new Intl.DateTimeFormat(undefined, { hour: "numeric", minute: "2-digit" });

/**
 * Message list + composer for one conversation, live over SignalR:
 * new messages arrive through the realtime cache updates, and typing indicators through the
 * conversation group the component joins while mounted.
 */
export function ChatThread({ conversationId, header }: { conversationId: string; header?: (detail: ConversationDetail) => ReactNode }) {
  const { user, isStaff } = useAuth();
  const { connection } = useRealtime();
  const queryClient = useQueryClient();
  const detail = useQuery({ queryKey: conversationKeys.detail(conversationId), queryFn: () => conversationsApi.get(conversationId) });
  const [draft, setDraft] = useState("");
  const [suggestionNote, setSuggestionNote] = useState<string | null>(null);
  const aiStatus = useQuery({ queryKey: aiKeys.status, queryFn: aiApi.status, staleTime: 5 * 60_000 });
  const [typing, setTyping] = useState<TypingEvent | null>(null);
  const bottom = useRef<HTMLDivElement>(null);
  const lastTypingSent = useRef(0);

  // Join the conversation group for typing indicators while this thread is open.
  useEffect(() => {
    if (!connection) return;
    connection.invoke("JoinConversation", conversationId).catch(() => undefined);
    return () => {
      connection.invoke("LeaveConversation", conversationId).catch(() => undefined);
    };
  }, [connection, conversationId]);

  useRealtimeEvent<TypingEvent>("Typing", (e) => {
    if (e.conversationId !== conversationId) return;
    setTyping(e.isTyping ? e : null);
  });

  // Clear a stale typing indicator after a few seconds of silence.
  useEffect(() => {
    if (!typing) return;
    const id = window.setTimeout(() => setTyping(null), 6000);
    return () => window.clearTimeout(id);
  }, [typing]);

  const messageCount = detail.data?.messages.length ?? 0;
  useEffect(() => {
    bottom.current?.scrollIntoView({ behavior: "smooth", block: "end" });
    setTyping(null);
  }, [messageCount]);

  const send = useMutation({
    mutationFn: (content: string) => conversationsApi.send(conversationId, content),
    onSuccess: (message: ChatMessage) => {
      queryClient.setQueryData<ConversationDetail>(conversationKeys.detail(conversationId), (old) =>
        old && !old.messages.some((m) => m.id === message.id) ? { ...old, messages: [...old.messages, message] } : old,
      );
      void queryClient.invalidateQueries({ queryKey: conversationKeys.detail(conversationId) });
    },
  });

  const suggest = useMutation({
    mutationFn: () => conversationsApi.suggestReply(conversationId),
    onSuccess: (s) => {
      if (!s.text) {
        setSuggestionNote("The knowledge base has nothing on this yet, so no draft was written.");
        return;
      }
      setDraft(s.text);
      setSuggestionNote(
        `Draft written by AI${s.grounded ? ` from ${s.citations.map((c) => c.title).filter((t, i, a) => a.indexOf(t) === i).join(", ")}` : ""}. Review it before sending.`,
      );
    },
    onError: (e) => setSuggestionNote(errorMessage(e)),
  });

  const feedback = useMutation({
    mutationFn: ({ messageId, helpful }: { messageId: string; helpful: boolean }) => conversationsApi.feedback(conversationId, messageId, helpful),
    onSuccess: (updated) =>
      queryClient.setQueryData<ConversationDetail>(conversationKeys.detail(conversationId), (old) =>
        old ? { ...old, messages: old.messages.map((m) => (m.id === updated.id ? updated : m)) } : old,
      ),
  });

  const notifyTyping = (isTyping: boolean) => {
    if (!connection) return;
    const now = Date.now();
    if (isTyping && now - lastTypingSent.current < 2500) return;
    lastTypingSent.current = isTyping ? now : 0;
    connection.invoke("Typing", conversationId, isTyping).catch(() => undefined);
  };

  const submit = () => {
    const content = draft.trim();
    if (!content || send.isPending) return;
    setDraft("");
    setSuggestionNote(null);
    notifyTyping(false);
    send.mutate(content, { onError: () => setDraft(content) });
  };

  if (detail.isPending) {
    return (
      <div className="space-y-3 p-5">
        <Skeleton className="h-10 w-2/3" />
        <Skeleton className="ml-auto h-10 w-1/2" />
        <Skeleton className="h-10 w-3/5" />
      </div>
    );
  }
  if (detail.isError) return <ErrorState error={detail.error} onRetry={() => detail.refetch()} />;

  const { conversation, messages } = detail.data;
  const closed = conversation.status === "Closed";
  const assistantName = aiStatus.data?.assistantName ?? "AI assistant";
  const botAnswering = !isStaff && send.isPending && conversation.status === "Bot";

  return (
    <div className="flex h-full min-h-0 flex-col">
      {header?.(detail.data)}
      <div className="min-h-0 flex-1 space-y-3 overflow-y-auto px-4 py-5 sm:px-6" aria-live="polite" aria-label="Messages">
        {messages.map((m) => (
          <MessageBubble
            key={m.id}
            message={m}
            mine={m.sender?.id === user?.id}
            assistantName={assistantName}
            citationLinks={isStaff ? "knowledge" : "help"}
            onFeedback={!isStaff && !closed ? (helpful) => feedback.mutate({ messageId: m.id, helpful }) : undefined}
          />
        ))}
        {botAnswering && (
          <p className="flex items-center gap-1.5 text-[0.8125rem] text-ink-muted" role="status">
            <Sparkles className="size-3.5 animate-pulse text-brand" aria-hidden /> {assistantName} is looking this up…
          </p>
        )}
        {typing && (
          <p className="text-[0.8125rem] text-ink-muted" role="status">
            {typing.name} is typing…
          </p>
        )}
        <div ref={bottom} />
      </div>
      <div className="border-t border-line p-3 sm:p-4">
        {closed ? (
          <p className="text-center text-sm text-ink-muted">This conversation has ended.</p>
        ) : (
          <form
            className="flex items-end gap-2"
            onSubmit={(e) => {
              e.preventDefault();
              submit();
            }}
          >
            <textarea
              value={draft}
              onChange={(e) => {
                setDraft(e.target.value);
                notifyTyping(e.target.value.length > 0);
              }}
              onKeyDown={(e) => {
                if (e.key === "Enter" && !e.shiftKey) {
                  e.preventDefault();
                  submit();
                }
              }}
              rows={1}
              maxLength={4000}
              placeholder="Write a message…"
              aria-label="Message"
              className="max-h-40 min-h-10 flex-1 resize-none rounded-control border border-line-strong bg-surface px-3 py-2 text-sm focus:border-brand focus:outline-none focus:ring-3 focus:ring-brand/15"
            />
            <Button type="submit" size="icon" className="size-10" aria-label="Send" loading={send.isPending} disabled={!draft.trim()}>
              {!send.isPending && <Send />}
            </Button>
          </form>
        )}
        {send.isError && <p role="alert" className="mt-2 text-sm text-danger">{errorMessage(send.error)}</p>}
        {isStaff && !closed && (
          <div className="mt-2 flex flex-wrap items-center gap-2">
            <Button variant="ghost" size="sm" onClick={() => suggest.mutate()} loading={suggest.isPending}>
              {!suggest.isPending && <Sparkles />} Draft reply with AI
            </Button>
            {aiStatus.data?.isDevelopmentMock && <DevelopmentMockNotice />}
            {suggestionNote && <p className="text-[0.8125rem] text-ink-muted" role="status">{suggestionNote}</p>}
          </div>
        )}
      </div>
    </div>
  );
}

function MessageBubble({
  message: m,
  mine,
  assistantName,
  citationLinks,
  onFeedback,
}: {
  message: ChatMessage;
  mine: boolean;
  assistantName: string;
  citationLinks: "help" | "knowledge";
  onFeedback?: (helpful: boolean) => void;
}) {
  if (m.role === "System") {
    return <p className="py-1 text-center text-[0.8125rem] text-ink-subtle">{m.content}</p>;
  }
  const isAssistant = m.role === "Assistant";
  const fromTeam = m.role === "Agent" || isAssistant;
  const name = m.sender?.name ?? (isAssistant ? assistantName : "?");
  return (
    <div className={cn("flex items-end gap-2", mine && "flex-row-reverse")}>
      {isAssistant ? (
        <span aria-hidden className="inline-flex size-7 shrink-0 items-center justify-center rounded-full bg-brand text-white">
          <Sparkles className="size-3.5" />
        </span>
      ) : (
        <Avatar name={name} src={m.sender?.avatarUrl} className="size-7 text-[0.6875rem]" />
      )}
      <div className={cn("max-w-[75%]", mine && "text-right")}>
        <div
          className={cn(
            "inline-block rounded-2xl px-3.5 py-2 text-left text-sm leading-relaxed",
            mine ? "whitespace-pre-wrap rounded-br-md bg-brand text-white" : fromTeam ? "rounded-bl-md bg-brand-soft text-ink" : "whitespace-pre-wrap rounded-bl-md bg-canvas text-ink ring-1 ring-line",
          )}
        >
          {isAssistant ? <AnswerText text={m.content} /> : fromTeam ? <span className="whitespace-pre-wrap">{m.content}</span> : m.content}
          {isAssistant && m.citations && <CitationList citations={m.citations} linkTo={citationLinks} compact />}
        </div>
        <div className={cn("mt-1 flex flex-wrap items-center gap-2 text-xs text-ink-subtle", mine && "justify-end")}>
          <span>
            {!mine && <>{name}{isAssistant && " (AI)"}, </>}
            {timeFormatter.format(new Date(m.createdAt))}
          </span>
          {isAssistant && m.model?.startsWith("mock") && <DevelopmentMockNotice />}
          {isAssistant && onFeedback && (
            <span className="inline-flex items-center gap-1">
              <span className="sr-only">Was this answer helpful?</span>
              <button
                type="button"
                onClick={() => onFeedback(true)}
                aria-pressed={m.feedback === 1}
                aria-label="Helpful"
                className={cn("rounded p-1 hover:bg-canvas hover:text-ink", m.feedback === 1 && "text-signal")}
              >
                <ThumbsUp className="size-3.5" />
              </button>
              <button
                type="button"
                onClick={() => onFeedback(false)}
                aria-pressed={m.feedback === -1}
                aria-label="Not helpful"
                className={cn("rounded p-1 hover:bg-canvas hover:text-ink", m.feedback === -1 && "text-danger")}
              >
                <ThumbsDown className="size-3.5" />
              </button>
            </span>
          )}
        </div>
      </div>
    </div>
  );
}
