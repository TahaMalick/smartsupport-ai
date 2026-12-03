import { http, unwrap } from "@/services/http";
import type { ApiResponse, PagedResult, PageQuery } from "@/types/api";
import type { ChatMessage, ConversationDetail, ConversationSummary, Invoice, SubscriptionDetail, TeamPerformance } from "@/types/chat";
import type { TicketDetail, TicketPriority } from "@/types/tickets";

export type InboxView = "open" | "waiting" | "mine" | "closed" | "all";

export interface ConversationQuery extends PageQuery {
  view?: InboxView;
}

export const conversationKeys = {
  all: ["conversations"] as const,
  list: (q: ConversationQuery) => ["conversations", "list", q] as const,
  detail: (id: string) => ["conversations", "detail", id] as const,
  waitingCount: ["conversations", "waiting-count"] as const,
};

export const conversationsApi = {
  list: (q: ConversationQuery) =>
    unwrap(http.get<ApiResponse<PagedResult<ConversationSummary>>>("/conversations", { params: { ...q, search: q.search || undefined } })),
  get: (id: string) => unwrap(http.get<ApiResponse<ConversationDetail>>(`/conversations/${id}`)),
  start: (message: string) => unwrap(http.post<ApiResponse<ConversationDetail>>("/conversations", { message })),
  send: (id: string, content: string) => unwrap(http.post<ApiResponse<ChatMessage>>(`/conversations/${id}/messages`, { content })),
  claim: (id: string) => unwrap(http.post<ApiResponse<ConversationDetail>>(`/conversations/${id}/claim`)),
  assign: (id: string, agentId: string | null) => unwrap(http.post<ApiResponse<ConversationDetail>>(`/conversations/${id}/assign`, { agentId })),
  close: (id: string) => unwrap(http.post<ApiResponse<ConversationDetail>>(`/conversations/${id}/close`)),
  convertToTicket: (id: string, input: { subject?: string; priority?: TicketPriority }) =>
    unwrap(http.post<ApiResponse<TicketDetail>>(`/conversations/${id}/convert-to-ticket`, input)),
};

export const teamPerformanceKeys = { team: (days: number) => ["analytics", "team", days] as const };
export const teamPerformanceApi = {
  get: (days: number) => unwrap(http.get<ApiResponse<TeamPerformance>>("/analytics/team", { params: { days } })),
};

export const billingKeys = {
  subscription: ["billing", "subscription"] as const,
  invoices: (page: number) => ["billing", "invoices", page] as const,
  all: ["billing"] as const,
};

export const billingApi = {
  subscription: () => unwrap(http.get<ApiResponse<SubscriptionDetail>>("/billing/subscription")),
  changePlan: (planId: string) => unwrap(http.post<ApiResponse<SubscriptionDetail>>("/billing/change-plan", { planId })),
  cancel: () => unwrap(http.post<ApiResponse<SubscriptionDetail>>("/billing/cancel")),
  resume: () => unwrap(http.post<ApiResponse<SubscriptionDetail>>("/billing/resume")),
  invoices: (page: number) => unwrap(http.get<ApiResponse<PagedResult<Invoice>>>("/billing/invoices", { params: { page, pageSize: 12 } })),
};
