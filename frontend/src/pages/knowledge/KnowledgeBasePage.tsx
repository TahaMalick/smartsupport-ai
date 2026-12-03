import { useState } from "react";
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Link } from "react-router";
import { toast } from "sonner";
import { BookOpen, Database, FilePlus2, FileText, FolderCog, HardDrive, MoreHorizontal, PenLine, RefreshCw, Trash2, Upload } from "lucide-react";
import { ConfirmDialog, EmptyState, ErrorState, PageHeader, Pagination, StatTile, TableSkeleton } from "@/components/common";
import { Button } from "@/components/ui/button";
import { Dialog } from "@/components/ui/dialog";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/components/ui/dropdown-menu";
import { Field, Input, Select, Textarea } from "@/components/ui/form-controls";
import { Badge, Panel, PanelHeader, Skeleton } from "@/components/ui/surface";
import { Table, TBody, TD, TH, THead, TR } from "@/components/ui/table";
import { useAuth } from "@/context/AuthContext";
import { formatBytes, knowledgeApi, knowledgeKeys, type KnowledgeQuery } from "@/features/knowledge/api";
import { AskAssistant, DocumentStatusBadge } from "@/features/knowledge/components";
import { useDebounce } from "@/hooks/useDebounce";
import { useDocumentTitle } from "@/hooks/useDocumentTitle";
import type { DocumentStatus, DocumentVisibility, KnowledgeDocument } from "@/types/ai";
import { ROLES } from "@/types/models";
import { errorMessage } from "@/utils/errors";
import { formatRelative } from "@/utils/format";

const ACCEPT = ".pdf,.docx,.txt,.md";

/**
 * Knowledge base: the documents the AI assistant answers from. Admins add files or write articles,
 * agents browse and test questions. Indexing runs in the background; the list refreshes while it does.
 */
export function KnowledgeBasePage() {
  useDocumentTitle("Knowledge base");
  const { hasRole } = useAuth();
  const isAdmin = hasRole(ROLES.BusinessAdmin);
  const queryClient = useQueryClient();

  const [search, setSearch] = useState("");
  const [status, setStatus] = useState<DocumentStatus | "">("");
  const [visibility, setVisibility] = useState<DocumentVisibility | "">("");
  const [categoryId, setCategoryId] = useState("");
  const [page, setPage] = useState(1);
  const debounced = useDebounce(search, 300);

  const query: KnowledgeQuery = {
    page,
    pageSize: 20,
    search: debounced || undefined,
    status: status || undefined,
    visibility: visibility || undefined,
    categoryId: categoryId || undefined,
  };

  const stats = useQuery({ queryKey: knowledgeKeys.stats, queryFn: knowledgeApi.stats });
  const categories = useQuery({ queryKey: knowledgeKeys.categories, queryFn: knowledgeApi.categories });
  const list = useQuery({
    queryKey: knowledgeKeys.list(query),
    queryFn: () => knowledgeApi.list(query),
    placeholderData: keepPreviousData,
    // Poll while anything on screen is still being indexed.
    refetchInterval: (q) => (q.state.data?.items.some((d) => d.status === "Pending" || d.status === "Processing") ? 2500 : false),
  });

  const [uploadOpen, setUploadOpen] = useState(false);
  const [articleOpen, setArticleOpen] = useState(false);
  const [categoriesOpen, setCategoriesOpen] = useState(false);
  const [editing, setEditing] = useState<KnowledgeDocument | null>(null);
  const [deleting, setDeleting] = useState<KnowledgeDocument | null>(null);

  const refresh = () => void queryClient.invalidateQueries({ queryKey: knowledgeKeys.all });

  const reindex = useMutation({
    mutationFn: (id: string) => knowledgeApi.reindex(id),
    onSuccess: () => {
      toast.success("Re-indexing has started.");
      refresh();
    },
    onError: (e) => toast.error(errorMessage(e)),
  });

  return (
    <>
      <PageHeader
        title="Knowledge base"
        description="The articles and documents the AI assistant answers from. Public items also appear in the help center."
        actions={
          isAdmin && (
            <>
              <Button variant="secondary" onClick={() => setCategoriesOpen(true)}>
                <FolderCog /> Categories
              </Button>
              <Button variant="secondary" onClick={() => setArticleOpen(true)}>
                <PenLine /> Write article
              </Button>
              <Button onClick={() => setUploadOpen(true)}>
                <Upload /> Upload document
              </Button>
            </>
          )
        }
      />

      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        {stats.isPending ? (
          Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-[7.25rem] rounded-panel" />)
        ) : stats.isError ? null : (
          <>
            <StatTile
              label="Documents"
              icon={BookOpen}
              value={stats.data.total}
              hint={stats.data.maxDocuments ? `of ${stats.data.maxDocuments} on your plan` : "Unlimited on your plan"}
            />
            <StatTile
              label="Ready for the assistant"
              icon={FileText}
              value={stats.data.indexed}
              hint={stats.data.processing ? `${stats.data.processing} being indexed` : stats.data.failed ? `${stats.data.failed} failed` : "All indexed"}
            />
            <StatTile label="Searchable passages" icon={Database} value={stats.data.chunks} hint="Chunks with embeddings" />
            <StatTile
              label="Storage"
              icon={HardDrive}
              value={formatBytes(stats.data.storageBytes)}
              hint={stats.data.maxStorageMb ? `of ${stats.data.maxStorageMb.toLocaleString()} MB` : "Unlimited"}
            />
          </>
        )}
      </div>

      <Panel className="mt-6">
        <PanelHeader title="Try the assistant" description="Ask what a customer would ask. As a team member you also get answers from internal documents." />
        <div className="p-5">
          <AskAssistant placeholder="e.g. How long do refunds take?" linkTo="knowledge" />
        </div>
      </Panel>

      <Panel className="mt-6">
        <div className="flex flex-wrap items-center gap-2 border-b border-line p-4">
          <Input
            value={search}
            onChange={(e) => {
              setSearch(e.target.value);
              setPage(1);
            }}
            placeholder="Search titles and file names"
            aria-label="Search documents"
            className="w-full sm:w-72"
          />
          <Select value={status} onChange={(e) => { setStatus(e.target.value as DocumentStatus | ""); setPage(1); }} aria-label="Status" className="w-36">
            <option value="">Any status</option>
            <option value="Indexed">Ready</option>
            <option value="Processing">Indexing</option>
            <option value="Pending">Queued</option>
            <option value="Failed">Failed</option>
          </Select>
          <Select value={visibility} onChange={(e) => { setVisibility(e.target.value as DocumentVisibility | ""); setPage(1); }} aria-label="Visibility" className="w-40">
            <option value="">Public and internal</option>
            <option value="Public">Public</option>
            <option value="Internal">Internal</option>
          </Select>
          <Select value={categoryId} onChange={(e) => { setCategoryId(e.target.value); setPage(1); }} aria-label="Category" className="w-44">
            <option value="">All categories</option>
            {categories.data?.map((c) => (
              <option key={c.id} value={c.id}>{c.name}</option>
            ))}
          </Select>
        </div>

        {list.isPending ? (
          <TableSkeleton columns={5} />
        ) : list.isError ? (
          <ErrorState error={list.error} onRetry={() => list.refetch()} />
        ) : list.data.items.length === 0 ? (
          <EmptyState
            icon={BookOpen}
            title={debounced || status || visibility || categoryId ? "No documents match these filters" : "No documents yet"}
            description={isAdmin ? "Upload PDFs, Word documents or text files, or write an article. The assistant can use them once they're indexed." : "Admins add documents here."}
            action={isAdmin && !(debounced || status || visibility || categoryId) && <Button onClick={() => setUploadOpen(true)}><FilePlus2 /> Add the first document</Button>}
          />
        ) : (
          <>
            <Table>
              <THead>
                <tr>
                  <TH>Document</TH>
                  <TH>Status</TH>
                  <TH>Visibility</TH>
                  <TH className="text-right">Passages</TH>
                  <TH>Added</TH>
                  {isAdmin && <TH className="w-12"><span className="sr-only">Actions</span></TH>}
                </tr>
              </THead>
              <TBody>
                {list.data.items.map((d) => (
                  <TR key={d.id}>
                    <TD>
                      <Link to={`/knowledge/${d.id}`} className="font-medium text-ink hover:text-brand hover:underline">{d.title}</Link>
                      <span className="block text-xs text-ink-muted">
                        {d.fileName} · {formatBytes(d.sizeBytes)}{d.categoryName && ` · ${d.categoryName}`}
                      </span>
                      {d.status === "Failed" && d.processingError && <span className="mt-1 block text-xs text-danger">{d.processingError}</span>}
                    </TD>
                    <TD><DocumentStatusBadge status={d.status} /></TD>
                    <TD><Badge tone={d.visibility === "Public" ? "brand" : "neutral"}>{d.visibility}</Badge></TD>
                    <TD className="tabular text-right">{d.status === "Indexed" ? d.chunkCount : "—"}</TD>
                    <TD className="text-ink-muted">
                      {formatRelative(d.createdAt)}
                      {d.uploadedBy && <span className="block text-xs">by {d.uploadedBy.name}</span>}
                    </TD>
                    {isAdmin && (
                      <TD>
                        <DropdownMenu>
                          <DropdownMenuTrigger asChild>
                            <Button variant="ghost" size="icon" aria-label={`Actions for ${d.title}`}><MoreHorizontal /></Button>
                          </DropdownMenuTrigger>
                          <DropdownMenuContent>
                            <DropdownMenuItem icon={<PenLine />} onSelect={() => setEditing(d)}>Edit details</DropdownMenuItem>
                            <DropdownMenuItem icon={<RefreshCw />} onSelect={() => reindex.mutate(d.id)} disabled={d.status === "Processing"}>
                              Re-index
                            </DropdownMenuItem>
                            <DropdownMenuItem icon={<Trash2 />} tone="danger" onSelect={() => setDeleting(d)}>Delete</DropdownMenuItem>
                          </DropdownMenuContent>
                        </DropdownMenu>
                      </TD>
                    )}
                  </TR>
                ))}
              </TBody>
            </Table>
            <Pagination page={list.data.page} totalPages={list.data.totalPages} totalCount={list.data.totalCount} pageSize={list.data.pageSize} onPageChange={setPage} />
          </>
        )}
      </Panel>

      {isAdmin && (
        <>
          <UploadDialog open={uploadOpen} onOpenChange={setUploadOpen} onDone={refresh} />
          <ArticleDialog open={articleOpen} onOpenChange={setArticleOpen} onDone={refresh} />
          <CategoriesDialog open={categoriesOpen} onOpenChange={setCategoriesOpen} onChanged={refresh} />
          {editing && <EditDialog document={editing} onClose={() => setEditing(null)} onDone={refresh} />}
          <ConfirmDialog
            open={!!deleting}
            onOpenChange={(open) => !open && setDeleting(null)}
            title="Delete document?"
            description={`"${deleting?.title}" will be removed from the knowledge base and the help center. The assistant stops using it immediately.`}
            confirmLabel="Delete document"
            onConfirm={async () => {
              if (!deleting) return;
              await knowledgeApi.remove(deleting.id);
              toast.success("Document deleted.");
              refresh();
            }}
          />
        </>
      )}
    </>
  );
}

type ControlProps = { id?: string; "aria-invalid"?: boolean; "aria-describedby"?: string };

function CategorySelect({ value, onChange, ...control }: { value: string; onChange: (id: string) => void } & ControlProps) {
  const categories = useQuery({ queryKey: knowledgeKeys.categories, queryFn: knowledgeApi.categories });
  return (
    <Select {...control} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="">No category</option>
      {categories.data?.map((c) => (
        <option key={c.id} value={c.id}>{c.name}</option>
      ))}
    </Select>
  );
}

function VisibilitySelect({ value, onChange, ...control }: { value: DocumentVisibility; onChange: (v: DocumentVisibility) => void } & ControlProps) {
  return (
    <Select {...control} value={value} onChange={(e) => onChange(e.target.value as DocumentVisibility)}>
      <option value="Public">Public: assistant, help center and agents</option>
      <option value="Internal">Internal: agents only</option>
    </Select>
  );
}

function UploadDialog({ open, onOpenChange, onDone }: { open: boolean; onOpenChange: (open: boolean) => void; onDone: () => void }) {
  const [file, setFile] = useState<File | null>(null);
  const [title, setTitle] = useState("");
  const [visibility, setVisibility] = useState<DocumentVisibility>("Public");
  const [categoryId, setCategoryId] = useState("");
  const [progress, setProgress] = useState(0);

  const reset = () => {
    setFile(null);
    setTitle("");
    setVisibility("Public");
    setCategoryId("");
    setProgress(0);
  };

  const upload = useMutation({
    mutationFn: () => knowledgeApi.upload({ file: file!, title: title.trim() || undefined, visibility, categoryId: categoryId || undefined }, setProgress),
    onSuccess: (doc) => {
      toast.success(`"${doc.title}" uploaded. Indexing has started.`);
      reset();
      onOpenChange(false);
      onDone();
    },
  });

  const tooLarge = !!file && file.size > 10 * 1024 * 1024;

  return (
    <Dialog
      open={open}
      onOpenChange={(next) => {
        if (upload.isPending) return;
        if (!next) { reset(); upload.reset(); }
        onOpenChange(next);
      }}
      title="Upload a document"
      description="PDF, Word (.docx), text or Markdown, up to 10 MB. Scanned PDFs need a text layer."
      footer={
        <>
          <Button variant="secondary" onClick={() => onOpenChange(false)} disabled={upload.isPending}>Cancel</Button>
          <Button onClick={() => upload.mutate()} loading={upload.isPending} disabled={!file || tooLarge}>
            {upload.isPending ? `Uploading ${progress}%` : "Upload"}
          </Button>
        </>
      }
    >
      <div className="space-y-4">
        <Field label="File" error={tooLarge ? "This file is larger than 10 MB." : undefined}>
          {(p) => (
          <Input
            {...p}
            type="file"
            accept={ACCEPT}
            onChange={(e) => {
              const next = e.target.files?.[0] ?? null;
              setFile(next);
              if (next && !title) setTitle(next.name.replace(/\.[^.]+$/, ""));
            }}
          />
          )}
        </Field>
        <Field label="Title" hint="Shown in citations and the help center.">
          {(p) => <Input {...p} value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} />}
        </Field>
        <Field label="Who can see it">{(p) => <VisibilitySelect {...p} value={visibility} onChange={setVisibility} />}</Field>
        <Field label="Category">{(p) => <CategorySelect {...p} value={categoryId} onChange={setCategoryId} />}</Field>
        {upload.isError && <p role="alert" className="rounded-control bg-danger-soft px-3 py-2 text-sm text-danger">{errorMessage(upload.error)}</p>}
      </div>
    </Dialog>
  );
}

function ArticleDialog({ open, onOpenChange, onDone }: { open: boolean; onOpenChange: (open: boolean) => void; onDone: () => void }) {
  const [title, setTitle] = useState("");
  const [content, setContent] = useState("");
  const [visibility, setVisibility] = useState<DocumentVisibility>("Public");
  const [categoryId, setCategoryId] = useState("");

  const save = useMutation({
    mutationFn: () => knowledgeApi.createArticle({ title: title.trim(), content, visibility, categoryId: categoryId || null }),
    onSuccess: (doc) => {
      toast.success(`"${doc.title}" saved. Indexing has started.`);
      setTitle("");
      setContent("");
      onOpenChange(false);
      onDone();
    },
  });

  return (
    <Dialog
      open={open}
      onOpenChange={(next) => !save.isPending && onOpenChange(next)}
      title="Write an article"
      description="Use ## headings to split topics; each section becomes a passage the assistant can cite."
      className="max-w-2xl"
      footer={
        <>
          <Button variant="secondary" onClick={() => onOpenChange(false)} disabled={save.isPending}>Cancel</Button>
          <Button onClick={() => save.mutate()} loading={save.isPending} disabled={!title.trim() || !content.trim()}>Save article</Button>
        </>
      }
    >
      <div className="space-y-4">
        <Field label="Title">{(p) => <Input {...p} value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} placeholder="e.g. Refund policy" />}</Field>
        <Field label="Content" hint="Markdown headings (##) and plain paragraphs.">
          {(p) => <Textarea {...p} value={content} onChange={(e) => setContent(e.target.value)} rows={12} maxLength={200000} className="font-mono text-[0.8125rem]" placeholder={"## Who can get a refund\nCustomers can request a refund within 14 days…"} />}
        </Field>
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Who can see it">{(p) => <VisibilitySelect {...p} value={visibility} onChange={setVisibility} />}</Field>
          <Field label="Category">{(p) => <CategorySelect {...p} value={categoryId} onChange={setCategoryId} />}</Field>
        </div>
        {save.isError && <p role="alert" className="rounded-control bg-danger-soft px-3 py-2 text-sm text-danger">{errorMessage(save.error)}</p>}
      </div>
    </Dialog>
  );
}

function EditDialog({ document: d, onClose, onDone }: { document: KnowledgeDocument; onClose: () => void; onDone: () => void }) {
  const [title, setTitle] = useState(d.title);
  const [visibility, setVisibility] = useState<DocumentVisibility>(d.visibility);
  const [categoryId, setCategoryId] = useState(d.categoryId ?? "");

  const save = useMutation({
    mutationFn: () => knowledgeApi.update(d.id, { title: title.trim(), visibility, categoryId: categoryId || null }),
    onSuccess: () => {
      toast.success("Document updated.");
      onDone();
      onClose();
    },
  });

  return (
    <Dialog
      open
      onOpenChange={(open) => !open && !save.isPending && onClose()}
      title="Edit document"
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={save.isPending}>Cancel</Button>
          <Button onClick={() => save.mutate()} loading={save.isPending} disabled={!title.trim()}>Save</Button>
        </>
      }
    >
      <div className="space-y-4">
        <Field label="Title">{(p) => <Input {...p} value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} />}</Field>
        <Field label="Who can see it">{(p) => <VisibilitySelect {...p} value={visibility} onChange={setVisibility} />}</Field>
        <Field label="Category">{(p) => <CategorySelect {...p} value={categoryId} onChange={setCategoryId} />}</Field>
        {save.isError && <p role="alert" className="rounded-control bg-danger-soft px-3 py-2 text-sm text-danger">{errorMessage(save.error)}</p>}
      </div>
    </Dialog>
  );
}

function CategoriesDialog({ open, onOpenChange, onChanged }: { open: boolean; onOpenChange: (open: boolean) => void; onChanged: () => void }) {
  const queryClient = useQueryClient();
  const categories = useQuery({ queryKey: knowledgeKeys.categories, queryFn: knowledgeApi.categories, enabled: open });
  const [name, setName] = useState("");

  const changed = () => {
    void queryClient.invalidateQueries({ queryKey: knowledgeKeys.categories });
    onChanged();
  };
  const create = useMutation({
    mutationFn: () => knowledgeApi.createCategory({ name: name.trim() }),
    onSuccess: () => {
      setName("");
      changed();
    },
  });
  const remove = useMutation({
    mutationFn: (id: string) => knowledgeApi.deleteCategory(id),
    onSuccess: changed,
    onError: (e) => toast.error(errorMessage(e)),
  });

  return (
    <Dialog open={open} onOpenChange={onOpenChange} title="Document categories" description="Categories group articles in the help center.">
      <form
        className="flex gap-2"
        onSubmit={(e) => {
          e.preventDefault();
          if (name.trim()) create.mutate();
        }}
      >
        <Input value={name} onChange={(e) => setName(e.target.value)} maxLength={64} placeholder="New category name" aria-label="New category name" />
        <Button type="submit" loading={create.isPending} disabled={!name.trim()}>Add</Button>
      </form>
      {create.isError && <p role="alert" className="mt-2 text-sm text-danger">{errorMessage(create.error)}</p>}
      <ul className="mt-4 divide-y divide-line rounded-control border border-line">
        {categories.isPending ? (
          <li className="p-3"><Skeleton className="h-5" /></li>
        ) : categories.data?.length === 0 ? (
          <li className="p-3 text-sm text-ink-muted">No categories yet.</li>
        ) : (
          categories.data?.map((c) => (
            <li key={c.id} className="flex items-center justify-between gap-3 px-3 py-2 text-sm">
              <span>
                {c.name} <span className="text-ink-muted">({c.documentCount})</span>
              </span>
              <Button variant="ghost" size="icon" aria-label={`Delete ${c.name}`} onClick={() => remove.mutate(c.id)} disabled={remove.isPending}>
                <Trash2 />
              </Button>
            </li>
          ))
        )}
      </ul>
    </Dialog>
  );
}
