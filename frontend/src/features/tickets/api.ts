import { http, unwrap, unwrapMessage } from "@/services/http";
import type { ApiResponse, PagedResult, PageQuery } from "@/types/api";
import type {
  TicketDetail,
  TicketHistoryEntry,
  TicketListItem,
  TicketPriority,
  TicketStatus,
} from "@/types/tickets";

export interface TicketQuery extends PageQuery {
  view?: "active" | "";
  status?: TicketStatus | "";
  priority?: TicketPriority | "";
  categoryId?: string;
  tagId?: string;
  mine?: boolean;
  unassigned?: boolean;
  assignedAgentId?: string;
  customerId?: string;
  slaBreached?: boolean;
  includeArchived?: boolean;
}

export interface NewTicketInput {
  subject: string;
  description: string;
  priority?: TicketPriority;
  categoryId?: string;
  customerId?: string;
  tagIds?: string[];
  files?: File[];
}

export interface UpdateTicketInput {
  subject: string;
  priority: TicketPriority;
  status: TicketStatus;
  categoryId?: string | null;
}

const clean = (q: object) =>
  Object.fromEntries(Object.entries(q).filter(([, v]) => v !== "" && v !== undefined && v !== null && v !== false));

export const ticketKeys = {
  all: ["tickets"] as const,
  list: (q: TicketQuery) => ["tickets", "list", q] as const,
  detail: (id: string) => ["tickets", "detail", id] as const,
  history: (id: string) => ["tickets", "history", id] as const,
};

export const ticketsApi = {
  list: (q: TicketQuery) => unwrap(http.get<ApiResponse<PagedResult<TicketListItem>>>("/tickets", { params: clean(q) })),
  get: (id: string) => unwrap(http.get<ApiResponse<TicketDetail>>(`/tickets/${id}`)),
  history: (id: string) => unwrap(http.get<ApiResponse<TicketHistoryEntry[]>>(`/tickets/${id}/history`)),

  create: (input: NewTicketInput) => {
    const form = new FormData();
    form.append("subject", input.subject);
    form.append("description", input.description);
    if (input.priority) form.append("priority", input.priority);
    if (input.categoryId) form.append("categoryId", input.categoryId);
    if (input.customerId) form.append("customerId", input.customerId);
    input.tagIds?.forEach((id) => form.append("tagIds", id));
    input.files?.forEach((f) => form.append("files", f));
    return unwrap(http.post<ApiResponse<TicketDetail>>("/tickets", form, { headers: { "Content-Type": "multipart/form-data" } }));
  },

  update: (id: string, input: UpdateTicketInput) => unwrap(http.put<ApiResponse<TicketDetail>>(`/tickets/${id}`, input)),
  assign: (id: string, agentId: string | null) => unwrap(http.post<ApiResponse<TicketDetail>>(`/tickets/${id}/assign`, { agentId })),
  setTags: (id: string, tagIds: string[]) => unwrap(http.put<ApiResponse<TicketDetail>>(`/tickets/${id}/tags`, { tagIds })),

  reply: (id: string, body: string, isInternalNote: boolean, files: File[]) => {
    const form = new FormData();
    form.append("body", body);
    form.append("isInternalNote", String(isInternalNote));
    files.forEach((f) => form.append("files", f));
    return unwrap(http.post<ApiResponse<TicketDetail>>(`/tickets/${id}/messages`, form, { headers: { "Content-Type": "multipart/form-data" } }));
  },

  close: (id: string) => unwrap(http.post<ApiResponse<TicketDetail>>(`/tickets/${id}/close`)),
  archive: (id: string, archived: boolean) =>
    unwrap(http.post<ApiResponse<TicketDetail>>(`/tickets/${id}/${archived ? "archive" : "unarchive"}`)),
  remove: (id: string) => unwrapMessage(http.delete<ApiResponse>(`/tickets/${id}`)),
  feedback: (id: string, rating: number, comment?: string) =>
    unwrap(http.post<ApiResponse<TicketDetail>>(`/tickets/${id}/feedback`, { rating, comment })),

  /** Downloads through the authenticated client and hands the file to the browser. */
  async download(ticketId: string, attachmentId: string, fileName: string) {
    const response = await http.get<Blob>(`/tickets/${ticketId}/attachments/${attachmentId}`, { responseType: "blob" });
    const url = URL.createObjectURL(response.data);
    const link = document.createElement("a");
    link.href = url;
    link.download = fileName;
    document.body.appendChild(link);
    link.click();
    link.remove();
    setTimeout(() => URL.revokeObjectURL(url), 10_000);
  },
};

export const MAX_FILE_BYTES = 10 * 1024 * 1024;
export const MAX_FILES = 5;
export const ALLOWED_EXTENSIONS = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".pdf", ".txt", ".log", ".csv", ".md", ".docx", ".xlsx", ".zip"];

/** Client-side pre-check that mirrors the server rules (the server re-validates the content). */
export function checkFiles(files: File[]): string | null {
  if (files.length > MAX_FILES) return `Attach at most ${MAX_FILES} files.`;
  for (const f of files) {
    const ext = f.name.slice(f.name.lastIndexOf(".")).toLowerCase();
    if (!ALLOWED_EXTENSIONS.includes(ext)) return `"${f.name}" isn't a supported file type.`;
    if (f.size > MAX_FILE_BYTES) return `"${f.name}" is larger than 10 MB.`;
  }
  return null;
}
