import { useState } from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Link, useParams } from "react-router";
import { ArrowLeft, BookOpen, MessagesSquare } from "lucide-react";
import { EmptyState, ErrorState, PageHeader } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/form-controls";
import { Badge, Panel, PanelHeader, Skeleton } from "@/components/ui/surface";
import { useAuth } from "@/context/AuthContext";
import { helpCenterApi, helpCenterKeys } from "@/features/knowledge/api";
import { AskAssistant } from "@/features/knowledge/components";
import { useDebounce } from "@/hooks/useDebounce";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { cn } from "@/utils/cn";
import { formatDate } from "@/utils/format";

/** Help center: ask a question (cited AI answer) or browse the organization's public articles. */
export function HelpCenterPage() {
  useDocumentTitle("Help center");
  const { user, isStaff } = useAuth();
  const [search, setSearch] = useState("");
  const [categoryId, setCategoryId] = useState<string | undefined>(undefined);
  const debounced = useDebounce(search, 300);

  const categories = useQuery({ queryKey: helpCenterKeys.categories, queryFn: helpCenterApi.categories });
  const query = { search: debounced || undefined, categoryId };
  const articles = useQuery({ queryKey: helpCenterKeys.list(query), queryFn: () => helpCenterApi.articles(query), placeholderData: keepPreviousData });

  return (
    <>
      <PageHeader title="Help center" description={`Answers and guides from ${user?.organizationName ?? "the team"}.`} />

      <Panel>
        <div className="p-5 sm:p-6">
          <h2 className="text-[0.9375rem] font-semibold text-ink">Ask a question</h2>
          <p className="mb-4 mt-0.5 text-sm text-ink-muted">The assistant answers from the articles below and shows where each answer comes from.</p>
          <AskAssistant
            placeholder="e.g. How do I return an item?"
            onNoAnswer={
              !isStaff && (
                <Button asChild size="sm" variant="secondary">
                  <Link to="/chat"><MessagesSquare /> Chat with us</Link>
                </Button>
              )
            }
          />
        </div>
      </Panel>

      <Panel className="mt-6">
        <PanelHeader
          title="Articles"
          actions={
            <Input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Filter articles" aria-label="Filter articles" className="w-56" />
          }
        />
        {(categories.data?.length ?? 0) > 0 && (
          <div className="flex flex-wrap gap-2 border-b border-line px-5 py-3" role="group" aria-label="Categories">
            {[{ id: undefined, name: "All" }, ...(categories.data ?? [])].map((c) => (
              <button
                key={c.id ?? "all"}
                type="button"
                aria-pressed={categoryId === c.id}
                onClick={() => setCategoryId(c.id)}
                className={cn(
                  "rounded-full border px-3 py-1 text-[0.8125rem]",
                  categoryId === c.id ? "border-brand bg-brand-soft text-brand" : "border-line text-ink-muted hover:text-ink",
                )}
              >
                {c.name}
              </button>
            ))}
          </div>
        )}
        {articles.isPending ? (
          <div className="space-y-3 p-5">{Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-14" />)}</div>
        ) : articles.isError ? (
          <ErrorState error={articles.error} onRetry={() => articles.refetch()} />
        ) : articles.data.items.length === 0 ? (
          <EmptyState icon={BookOpen} title={debounced || categoryId ? "No articles match" : "No articles yet"} description={isStaff ? "Public documents from the knowledge base appear here." : undefined} />
        ) : (
          <ul className="divide-y divide-line">
            {articles.data.items.map((a) => (
              <li key={a.id}>
                <Link to={`/help/${a.id}`} className="block px-5 py-4 hover:bg-canvas/70">
                  <span className="flex items-center gap-2">
                    <span className="font-medium text-ink">{a.title}</span>
                    {a.categoryName && <Badge>{a.categoryName}</Badge>}
                  </span>
                  <span className="mt-1 line-clamp-2 block text-sm text-ink-muted">{a.snippet}</span>
                </Link>
              </li>
            ))}
          </ul>
        )}
      </Panel>
    </>
  );
}

/** A help center article, rebuilt from its indexed sections. */
export function HelpArticlePage() {
  const { id = "" } = useParams();
  const { isStaff } = useAuth();
  const article = useQuery({ queryKey: helpCenterKeys.article(id), queryFn: () => helpCenterApi.article(id) });
  useDocumentTitle(article.data?.title ?? "Help center");

  return (
    <>
      <Link to="/help" className="mb-3 inline-flex items-center gap-1 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" /> Help center
      </Link>
      {article.isPending ? (
        <div className="space-y-3"><Skeleton className="h-9 w-1/2" /><Skeleton className="h-64 rounded-panel" /></div>
      ) : article.isError ? (
        <Panel><ErrorState error={article.error} onRetry={() => article.refetch()} /></Panel>
      ) : (
        <article className="max-w-3xl">
          <h1 className="text-2xl font-semibold tracking-tight text-ink">{article.data.title}</h1>
          <p className="mt-1 flex items-center gap-2 text-sm text-ink-muted">
            {article.data.categoryName && <Badge>{article.data.categoryName}</Badge>}
            Updated {formatDate(article.data.updatedAt)}
          </p>
          <Panel className="mt-6 px-6 py-5 sm:px-8 sm:py-7">
            {article.data.sections.map((s, i) => (
              <section key={i} className={cn(i > 0 && "mt-6")}>
                {s.heading && s.heading !== article.data.title && <h2 className="mb-2 text-lg font-semibold text-ink">{s.heading}</h2>}
                {s.pageNumber && article.data.sections.length > 1 && <p className="mb-1 text-xs text-ink-subtle">Page {s.pageNumber}</p>}
                {s.content.split(/\n{2,}/).map((p, j) => (
                  <p key={j} className="mt-2 whitespace-pre-wrap leading-relaxed text-ink first:mt-0">{p}</p>
                ))}
              </section>
            ))}
          </Panel>
          {!isStaff && (
            <p className="mt-6 text-sm text-ink-muted">
              Still need help? <Link to="/chat" className="font-medium text-brand hover:underline">Chat with us</Link> or{" "}
              <Link to="/tickets/new" className="font-medium text-brand hover:underline">open a request</Link>.
            </p>
          )}
        </article>
      )}
    </>
  );
}
