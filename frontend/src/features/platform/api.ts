import { http, unwrap } from "@/services/http";
import type { ApiResponse, PagedResult, PageQuery } from "@/types/api";
import type { OrganizationStatus, PlatformOrganization, PlatformStats } from "@/types/models";

export interface PlatformOrgQuery extends PageQuery {
  status?: OrganizationStatus | "";
}

export const platformKeys = {
  stats: ["platform", "stats"] as const,
  organizations: (q: PlatformOrgQuery) => ["platform", "organizations", q] as const,
  all: ["platform"] as const,
};

export const platformApi = {
  stats: () => unwrap(http.get<ApiResponse<PlatformStats>>("/platform/stats")),
  organizations: (q: PlatformOrgQuery) =>
    unwrap(
      http.get<ApiResponse<PagedResult<PlatformOrganization>>>("/platform/organizations", {
        params: Object.fromEntries(Object.entries(q).filter(([, v]) => v !== "" && v !== undefined)),
      }),
    ),
  setStatus: (id: string, status: OrganizationStatus, reason?: string) =>
    unwrap(http.put<ApiResponse<PlatformOrganization>>(`/platform/organizations/${id}/status`, { status, reason })),
};
