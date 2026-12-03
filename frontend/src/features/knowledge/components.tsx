import { Fragment, useRef, useState, type ReactNode } from "react";
import { Link } from "react-router";
import { FlaskConical, Search, Sparkles, UserRoundCheck } from "lucide-react";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/form-controls";
import { Badge } from "@/components/ui/surface";
import type { AssistantAnswer, AssistantCitation, DocumentStatus } from "@/types/ai";
import { DOCUMENT_STATUS_LABELS } from "@/types/ai";
import { cn } from "@/utils/cn";
import { errorMessage } from "@/utils/errors";
import { aiApi } from "./api";

const STATUS_TONE: Record<DocumentStatus, "neutral" | "brand" | "success" | "danger"> = {
  Pending: "neutral",
  Processing: "brand",
  Indexed: "success",
  Failed: "danger",
};

export function DocumentStatusBadge({ status }: { status: DocumentStatus }) {
  return <Badge tone={STATUS_TONE[status]}>{DOCUMENT_STATUS_LABELS[status]}</Badge>;
}

/** Shown wherever answers come from the offline development provider instead of OpenAI. */
export function DevelopmentMockNotice({ className }: { className?: string }) {
  return (
    <Badge tone="warning" className={className} title="No OpenAI API key is configured. Answers quote the knowledge base directly.">
      <FlaskConical className="size-3" aria-hidden /> Development AI
    </Badge>
  );
}

/** Answer text with [n] citation markers rendered as small source references. */
export function AnswerText({ text, className }: { text: string; className?: string }) {
  const parts = text.split(/(\[\d{1,2}\])/g);
  return (
    <p className={cn("whitespace-pre-wrap leading-relaxed", className)}>
      {parts.map((part, i) =>
        /^\[\d{1,2}\]$/.test(part) ? (
          <sup key={i} className="mx-0.5 rounded bg-brand/10 px-1 text-[0.6875rem] font-semibold text-brand">
            {part.slice(1, -1)}
          </sup>
        ) : (
          <Fragment key={i}>{part}</Fragment>
        ),
      )}
    </p>
  );
}

/**
 * Numbered sources behind an answer. Customers are linked to the help center article; staff to the
 * knowledge base document (which may be internal).
 */
export function CitationList({ citations, linkTo = "help", compact }: { citations: AssistantCitation[]; linkTo?: "help" | "knowledge"; compact?: boolean }) {
  if (citations.length === 0) return null;
  return (
    <div className={cn(compact ? "mt-2" : "mt-4")}>
      <p className="text-xs font-medium text-ink-muted">Sources</p>
      <ol className="mt-1.5 space-y-1.5">
        {citations.map((c) => (
          <li key={`${c.chunkId}-${c.number}`} className="flex gap-2 text-[0.8125rem]">
            <span className="tabular mt-px inline-flex size-4 shrink-0 items-center justify-center rounded bg-brand/10 text-[0.6875rem] font-semibold text-brand">
              {c.number}
            </span>
            <span className="min-w-0">
              <Link
                to={linkTo === "help" ? `/help/${c.documentId}` : `/knowledge/${c.documentId}`}
                className="font-medium text-ink hover:text-brand hover:underline"
              >
                {c.title}
                {c.heading && <span className="font-normal text-ink-muted"> — {c.heading}</span>}
                {c.pageNumber && <span className="font-normal text-ink-muted">, page {c.pageNumber}</span>}
              </Link>
              {!compact && <span className="mt-0.5 line-clamp-2 block text-ink-muted">{c.excerpt}</span>}
            </span>
          </li>
        ))}
      </ol>
    </div>
  );
}

type AskState =
  | { phase: "idle" }
  | { phase: "streaming"; text: string; sources: AssistantCitation[] }
  | { phase: "done"; answer: AssistantAnswer; sources: AssistantCitation[] }
  | { phase: "error"; message: string };

/**
 * Question box with a streamed, cited answer from the knowledge base. Customers get answers from public
 * articles; staff also from internal documents (the server decides, based on the signed-in role).
 */
export function AskAssistant({
  placeholder = "Ask a question…",
  linkTo = "help",
  onNoAnswer,
  className,
}: {
  placeholder?: string;
  linkTo?: "help" | "knowledge";
  /** Rendered under an answer the knowledge base couldn't give (e.g. a "start a chat" button). */
  onNoAnswer?: ReactNode;
  className?: string;
}) {
  const [question, setQuestion] = useState("");
  const [state, setState] = useState<AskState>({ phase: "idle" });
  const abort = useRef<AbortController | null>(null);

  const ask = async () => {
    const q = question.trim();
    if (!q) return;
    abort.current?.abort();
    const controller = new AbortController();
    abort.current = controller;
    let sources: AssistantCitation[] = [];
    setState({ phase: "streaming", text: "", sources });

    try {
      await aiApi.askStream(
        q,
        (event) => {
          switch (event.type) {
            case "sources":
              sources = event.sources;
              setState({ phase: "streaming", text: "", sources });
              break;
            case "delta":
              setState((s) => (s.phase === "streaming" ? { ...s, text: s.text + event.text } : s));
              break;
            case "done":
              setState({ phase: "done", answer: event.answer, sources });
              break;
            case "error":
              setState({ phase: "error", message: event.message });
              break;
          }
        },
        controller.signal,
      );
    } catch (e) {
      if (!controller.signal.aborted) setState({ phase: "error", message: errorMessage(e) });
    }
  };

  const busy = state.phase === "streaming";

  return (
    <div className={className}>
      <form
        role="search"
        className="flex gap-2"
        onSubmit={(e) => {
          e.preventDefault();
          void ask();
        }}
      >
        <div className="relative flex-1">
          <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-ink-subtle" aria-hidden />
          <Input
            value={question}
            onChange={(e) => setQuestion(e.target.value)}
            placeholder={placeholder}
            maxLength={2000}
            aria-label="Your question"
            className="pl-9"
          />
        </div>
        <Button type="submit" loading={busy} disabled={!question.trim()}>
          {!busy && <Sparkles />} Ask
        </Button>
      </form>

      {state.phase !== "idle" && (
        <div className="mt-4 rounded-panel border border-line bg-canvas/60 p-4" aria-live="polite">
          {state.phase === "streaming" && (
            state.text ? (
              <AnswerText text={state.text} className="text-sm text-ink" />
            ) : (
              <p className="text-sm text-ink-muted">{state.sources.length ? "Writing an answer…" : "Searching the knowledge base…"}</p>
            )
          )}
          {state.phase === "done" &&
            (state.answer.answered ? (
              <>
                <div className="mb-2 flex items-center gap-2">
                  <Sparkles className="size-4 text-brand" aria-hidden />
                  <span className="text-xs font-medium text-ink-muted">Answer from the knowledge base</span>
                  {state.answer.isDevelopmentMock && <DevelopmentMockNotice />}
                </div>
                <AnswerText text={state.answer.answer} className="text-sm text-ink" />
                <CitationList citations={state.answer.citations} linkTo={linkTo} />
              </>
            ) : (
              <div className="flex flex-wrap items-center gap-3">
                <UserRoundCheck className="size-4 text-ink-muted" aria-hidden />
                <p className="flex-1 text-sm text-ink-muted">
                  The knowledge base doesn't cover this yet.
                  {state.sources.length === 0 ? " No article matched your question." : " The matching articles don't answer it."}
                </p>
                {onNoAnswer}
              </div>
            ))}
          {state.phase === "error" && (
            <p role="alert" className="text-sm text-danger">
              {state.message}
            </p>
          )}
        </div>
      )}
    </div>
  );
}
