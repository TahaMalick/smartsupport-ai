import { http, unwrap, unwrapMessage } from "@/services/http";
import type { ApiResponse, PagedResult, PageQuery } from "@/types/api";
import type {
  Agent,
  AgentStatus,
  AppNotification,
  Category,
  CustomerSummary,
  DashboardAnalytics,
  SlaPolicy,
  TagAdmin,
} from "@/types/tickets";

// Categories, tags and SLA targets ------------------------------------------------------------

export const taxonomyKeys = {
  categories: ["taxonomy", "categories"] as const,
  tags: ["taxonomy", "tags"] as const,
  sla: ["taxonomy", "sla"] as const,
};

export const taxonomyApi = {
  categories: () => unwrap(http.get<ApiResponse<Category[]>>("/organization/categories")),
  createCategory: (input: { name: string; description?: string; color?: string }) =>
    unwrap(http.post<ApiResponse<Category>>("/organization/categories", input)),
  updateCategory: (id: string, input: { name: string; description?: string; color?: string }) =>
    unwrap(http.put<ApiResponse<Category>>(`/organization/categories/${id}`, input)),
  deleteCategory: (id: string) => unwrapMessage(http.delete<ApiResponse>(`/organization/categories/${id}`)),

  tags: () => unwrap(http.get<ApiResponse<TagAdmin[]>>("/organization/tags")),
  createTag: (input: { name: string; color?: string }) => unwrap(http.post<ApiResponse<TagAdmin>>("/organization/tags", input)),
  deleteTag: (id: string) => unwrapMessage(http.delete<ApiResponse>(`/organization/tags/${id}`)),

  sla: () => unwrap(http.get<ApiResponse<SlaPolicy[]>>("/organization/sla-policies")),
  updateSla: (policies: SlaPolicy[]) => unwrap(http.put<ApiResponse<SlaPolicy[]>>("/organization/sla-policies", { policies })),
};

// Team directory -------------------------------------------------------------------------------

export const directoryKeys = {
  agents: ["directory", "agents"] as const,
  customers: (q: PageQuery) => ["directory", "customers", q] as const,
};

export const directoryApi = {
  agents: () => unwrap(http.get<ApiResponse<Agent[]>>("/team/agents")),
  customers: (q: PageQuery) =>
    unwrap(http.get<ApiResponse<PagedResult<CustomerSummary>>>("/team/customers", { params: { ...q, search: q.search || undefined } })),
  setMyStatus: (status: AgentStatus) => unwrap(http.put<ApiResponse<Agent>>("/team/availability/me", { status })),
};

// Notifications --------------------------------------------------------------------------------

export const notificationKeys = {
  all: ["notifications"] as const,
  list: (q: PageQuery & { unreadOnly?: boolean }) => ["notifications", "list", q] as const,
  unread: ["notifications", "unread"] as const,
};

export const notificationsApi = {
  list: (q: PageQuery & { unreadOnly?: boolean }) =>
    unwrap(http.get<ApiResponse<PagedResult<AppNotification>>>("/notifications", { params: q })),
  unreadCount: () => unwrap(http.get<ApiResponse<number>>("/notifications/unread-count")),
  markRead: (id: string) => unwrapMessage(http.post<ApiResponse>(`/notifications/${id}/read`)),
  markAllRead: () => unwrapMessage(http.post<ApiResponse>("/notifications/read-all")),
};

// Analytics ------------------------------------------------------------------------------------

export const analyticsKeys = { dashboard: (days: number) => ["analytics", "dashboard", days] as const };

export const analyticsApi = {
  dashboard: (days = 14) => unwrap(http.get<ApiResponse<DashboardAnalytics>>("/analytics/dashboard", { params: { days } })),
};
