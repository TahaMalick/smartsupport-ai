import { useQuery } from "@tanstack/react-query";
import { Link, useParams } from "react-router";
import { toast } from "sonner";
import { ArrowLeft, Download } from "lucide-react";
import { ErrorState, PageHeader } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Badge, Panel, PanelHeader, Skeleton } from "@/components/ui/surface";
import { formatBytes, knowledgeApi, knowledgeKeys } from "@/features/knowledge/api";
import { DocumentStatusBadge } from "@/features/knowledge/components";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import { errorMessage } from "@/utils/errors";
import { formatDateTime } from "@/utils/format";

/** One knowledge document with the passages (chunks) the assistant searches. */
export function KnowledgeDocumentPage() {
  const { id = "" } = useParams();
  const detail = useQuery({
    queryKey: knowledgeKeys.detail(id),
    queryFn: () => knowledgeApi.get(id),
    refetchInterval: (q) => (q.state.data && ["Pending", "Processing"].includes(q.state.data.document.status) ? 2500 : false),
  });
  useDocumentTitle(detail.data?.document.title ?? "Document");

  if (detail.isPending) {
    return (
      <div className="space-y-4">
        <Skeleton className="h-10 w-1/2" />
        <Skeleton className="h-40 rounded-panel" />
      </div>
    );
  }
  if (detail.isError) return <Panel><ErrorState error={detail.error} onRetry={() => detail.refetch()} /></Panel>;

  const { document: d, chunks, totalChunks } = detail.data;

  return (
    <>
      <Link to="/knowledge" className="mb-3 inline-flex items-center gap-1 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" /> Knowledge base
      </Link>
      <PageHeader
        title={d.title}
        description={
          <span className="flex flex-wrap items-center gap-2">
            <DocumentStatusBadge status={d.status} />
            <Badge tone={d.visibility === "Public" ? "brand" : "neutral"}>{d.visibility}</Badge>
            {d.categoryName && <Badge>{d.categoryName}</Badge>}
            <span>{d.fileName} · {formatBytes(d.sizeBytes)} · version {d.version}</span>
          </span>
        }
        actions={
          <Button
            variant="secondary"
            onClick={() => knowledgeApi.download(d).catch((e) => toast.error(errorMessage(e)))}
          >
            <Download /> Download original
          </Button>
        }
      />

      {d.status === "Failed" && (
        <p role="alert" className="mb-6 rounded-panel border border-danger/20 bg-danger-soft px-4 py-3 text-sm text-danger">
          Indexing failed: {d.processingError ?? "unknown error"}. Fix the file and upload it again, or re-index it from the knowledge base.
        </p>
      )}

      <div className="grid gap-6 lg:grid-cols-[1fr_18rem]">
        <Panel>
          <PanelHeader
            title="Passages"
            description={
              d.status === "Indexed"
                ? `${totalChunks} passages the assistant can cite${totalChunks > chunks.length ? `; the first ${chunks.length} are shown` : ""}.`
                : "Passages appear once indexing finishes."
            }
          />
          {chunks.length === 0 ? (
            <p className="p-5 text-sm text-ink-muted">{d.status === "Indexed" ? "No passages." : "Indexing…"}</p>
          ) : (
            <ol className="divide-y divide-line">
              {chunks.map((c) => (
                <li key={c.id} className="px-5 py-4">
                  <p className="mb-1.5 flex flex-wrap items-center gap-2 text-xs text-ink-muted">
                    <span className="tabular font-semibold text-ink">#{c.chunkIndex + 1}</span>
                    {c.heading && <span className="font-medium text-ink">{c.heading}</span>}
                    {c.pageNumber && <span>page {c.pageNumber}</span>}
                    <span className="tabular">~{c.tokenCount} tokens</span>
                  </p>
                  <p className="whitespace-pre-wrap text-sm leading-relaxed text-ink">{c.content}</p>
                </li>
              ))}
            </ol>
          )}
        </Panel>

        <Panel className="h-fit">
          <PanelHeader title="Details" />
          <dl className="space-y-3 p-5 text-sm">
            <Detail label="Uploaded by" value={d.uploadedBy?.name ?? "—"} />
            <Detail label="Added" value={formatDateTime(d.createdAt)} />
            <Detail label="Last indexed" value={formatDateTime(d.indexedAt)} />
            <Detail label="File type" value={d.contentType} />
            <Detail
              label="Used for"
              value={d.visibility === "Public" ? "AI assistant, help center and agents" : "Agents only (reply drafts and team questions)"}
            />
          </dl>
        </Panel>
      </div>
    </>
  );
}

function Detail({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt className="text-ink-muted">{label}</dt>
      <dd className="mt-0.5 text-ink">{value}</dd>
    </div>
  );
}
