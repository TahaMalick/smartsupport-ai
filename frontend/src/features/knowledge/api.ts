import { API_BASE_URL, http, refreshSession, tokenStore, unwrap, unwrapMessage } from "@/services/http";
import type { ApiResponse, PagedResult, PageQuery } from "@/types/api";
import type {
  AiStatus,
  AiUsageSummary,
  AskStreamEvent,
  AssistantAnswer,
  DocumentCategory,
  DocumentStatus,
  DocumentVisibility,
  HelpArticle,
  HelpArticleSummary,
  KnowledgeDocument,
  KnowledgeDocumentDetail,
  KnowledgeStats,
} from "@/types/ai";
import { ApiError } from "@/utils/errors";

export interface KnowledgeQuery extends PageQuery {
  status?: DocumentStatus;
  visibility?: DocumentVisibility;
  categoryId?: string;
}

export const knowledgeKeys = {
  all: ["knowledge"] as const,
  list: (q: KnowledgeQuery) => ["knowledge", "list", q] as const,
  stats: ["knowledge", "stats"] as const,
  detail: (id: string) => ["knowledge", "detail", id] as const,
  categories: ["knowledge", "categories"] as const,
};

const clean = <T extends object>(q: T) =>
  Object.fromEntries(Object.entries(q).filter(([, v]) => v !== undefined && v !== "")) as Partial<T>;

export const knowledgeApi = {
  list: (q: KnowledgeQuery) => unwrap(http.get<ApiResponse<PagedResult<KnowledgeDocument>>>("/knowledge/documents", { params: clean(q) })),
  stats: () => unwrap(http.get<ApiResponse<KnowledgeStats>>("/knowledge/stats")),
  get: (id: string) => unwrap(http.get<ApiResponse<KnowledgeDocumentDetail>>(`/knowledge/documents/${id}`)),
  upload: (
    input: { file: File; title?: string; visibility: DocumentVisibility; categoryId?: string },
    onProgress?: (percent: number) => void,
  ) => {
    const form = new FormData();
    form.append("file", input.file);
    if (input.title) form.append("title", input.title);
    form.append("visibility", input.visibility);
    if (input.categoryId) form.append("categoryId", input.categoryId);
    return unwrap(
      http.post<ApiResponse<KnowledgeDocument>>("/knowledge/documents", form, {
        headers: { "Content-Type": "multipart/form-data" },
        onUploadProgress: (e) => e.total && onProgress?.(Math.round((e.loaded / e.total) * 100)),
      }),
    );
  },
  createArticle: (input: { title: string; content: string; visibility: DocumentVisibility; categoryId?: string | null }) =>
    unwrap(http.post<ApiResponse<KnowledgeDocument>>("/knowledge/articles", input)),
  update: (id: string, input: { title: string; visibility: DocumentVisibility; categoryId?: string | null }) =>
    unwrap(http.put<ApiResponse<KnowledgeDocument>>(`/knowledge/documents/${id}`, input)),
  reindex: (id: string) => unwrap(http.post<ApiResponse<KnowledgeDocument>>(`/knowledge/documents/${id}/reindex`)),
  remove: (id: string) => unwrapMessage(http.delete<ApiResponse>(`/knowledge/documents/${id}`)),
  /** Downloads the original file through the authenticated client and saves it in the browser. */
  download: async (doc: Pick<KnowledgeDocument, "id" | "fileName">) => {
    const response = await http.get<Blob>(`/knowledge/documents/${doc.id}/file`, { responseType: "blob" });
    const url = URL.createObjectURL(response.data);
    const link = document.createElement("a");
    link.href = url;
    link.download = doc.fileName;
    link.click();
    URL.revokeObjectURL(url);
  },
  categories: () => unwrap(http.get<ApiResponse<DocumentCategory[]>>("/knowledge/categories")),
  createCategory: (input: { name: string; description?: string }) =>
    unwrap(http.post<ApiResponse<DocumentCategory>>("/knowledge/categories", input)),
  deleteCategory: (id: string) => unwrapMessage(http.delete<ApiResponse>(`/knowledge/categories/${id}`)),
};

export const helpCenterKeys = {
  list: (q: { search?: string; categoryId?: string; page?: number }) => ["help-center", "list", q] as const,
  article: (id: string) => ["help-center", "article", id] as const,
  categories: ["help-center", "categories"] as const,
};

export const helpCenterApi = {
  articles: (q: { search?: string; categoryId?: string; page?: number }) =>
    unwrap(http.get<ApiResponse<PagedResult<HelpArticleSummary>>>("/help-center/articles", { params: { pageSize: 50, ...clean(q) } })),
  article: (id: string) => unwrap(http.get<ApiResponse<HelpArticle>>(`/help-center/articles/${id}`)),
  categories: () => unwrap(http.get<ApiResponse<DocumentCategory[]>>("/help-center/categories")),
};

export const aiKeys = {
  status: ["ai", "status"] as const,
  usage: ["ai", "usage"] as const,
};

export const aiApi = {
  status: () => unwrap(http.get<ApiResponse<AiStatus>>("/ai/status")),
  usage: () => unwrap(http.get<ApiResponse<AiUsageSummary>>("/ai/usage")),
  ask: (question: string) => unwrap(http.post<ApiResponse<AssistantAnswer>>("/ai/ask", { question })),

  /**
   * Streams an answer over server-sent events. Uses fetch (axios can't read a streaming body in the browser)
   * with the in-memory access token, refreshing it once on 401 like the axios client does.
   */
  async askStream(question: string, onEvent: (event: AskStreamEvent) => void, signal?: AbortSignal): Promise<void> {
    const send = () =>
      fetch(`${API_BASE_URL}/ai/ask/stream`, {
        method: "POST",
        credentials: "include",
        signal,
        headers: {
          "Content-Type": "application/json",
          Accept: "text/event-stream",
          ...(tokenStore.get() ? { Authorization: `Bearer ${tokenStore.get()}` } : {}),
        },
        body: JSON.stringify({ question }),
      });

    let response = await send();
    if (response.status === 401 && (await refreshSession())) response = await send();

    if (!response.ok || !response.body) {
      const body = (await response.json().catch(() => null)) as ApiResponse | null;
      throw new ApiError(body?.message ?? `Request failed (${response.status}).`, response.status, body?.errors ?? {}, body?.traceId);
    }

    const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
    let buffer = "";
    for (;;) {
      const { value, done } = await reader.read();
      if (done) break;
      buffer += value;
      let boundary: number;
      while ((boundary = buffer.indexOf("\n\n")) >= 0) {
        const block = buffer.slice(0, boundary);
        buffer = buffer.slice(boundary + 2);
        const type = /^event: (.+)$/m.exec(block)?.[1];
        const data = /^data: (.*)$/m.exec(block)?.[1];
        if (!type || data === undefined) continue;
        const payload = JSON.parse(data) as Record<string, unknown>;
        onEvent({ ...payload, type } as AskStreamEvent);
      }
    }
  },
};

export const formatBytes = (bytes: number) => {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
};
