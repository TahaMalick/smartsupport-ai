import { http, unwrap, unwrapMessage } from "@/services/http";
import type { ApiResponse, PagedResult, PageQuery } from "@/types/api";
import type { Invitation, InvitationStatus, Role, TeamMember } from "@/types/models";

export interface MemberQuery extends PageQuery {
  role?: Role | "";
  isActive?: boolean;
}

export interface InvitationQuery extends PageQuery {
  status?: InvitationStatus | "";
}

/** Drops empty values so they are not sent as `?role=` (which the API would treat as a filter). */
function clean<T extends object>(params: T) {
  return Object.fromEntries(Object.entries(params).filter(([, v]) => v !== "" && v !== undefined && v !== null));
}

export const teamKeys = {
  members: (q: MemberQuery) => ["team", "members", q] as const,
  invitations: (q: InvitationQuery) => ["team", "invitations", q] as const,
  all: ["team"] as const,
};

export const teamApi = {
  members: (q: MemberQuery) =>
    unwrap(http.get<ApiResponse<PagedResult<TeamMember>>>("/users", { params: clean(q) })),
  changeRole: (id: string, role: Role) =>
    unwrap(http.put<ApiResponse<TeamMember>>(`/users/${id}/role`, { role })),
  setActive: (id: string, active: boolean) =>
    unwrap(http.post<ApiResponse<TeamMember>>(`/users/${id}/${active ? "activate" : "deactivate"}`)),

  invitations: (q: InvitationQuery) =>
    unwrap(http.get<ApiResponse<PagedResult<Invitation>>>("/invitations", { params: clean(q) })),
  invite: (email: string, role: Role) => unwrap(http.post<ApiResponse<Invitation>>("/invitations", { email, role })),
  resend: (id: string) => unwrap(http.post<ApiResponse<Invitation>>(`/invitations/${id}/resend`)),
  revoke: (id: string) => unwrapMessage(http.delete<ApiResponse>(`/invitations/${id}`)),
};
