import { http, unwrap, unwrapMessage } from "@/services/http";
import type { ApiResponse } from "@/types/api";
import type { Session, User } from "@/types/models";

export interface UpdateProfileInput {
  firstName: string;
  lastName: string;
  jobTitle?: string;
  timeZone?: string;
  avatarUrl?: string;
}

export const profileKeys = {
  me: ["profile"] as const,
  sessions: ["profile", "sessions"] as const,
};

export const profileApi = {
  me: () => unwrap(http.get<ApiResponse<User>>("/profile")),
  update: (input: UpdateProfileInput) => unwrap(http.put<ApiResponse<User>>("/profile", input)),
  changePassword: (input: { currentPassword: string; newPassword: string }) =>
    unwrapMessage(http.post<ApiResponse>("/profile/change-password", input)),
  resendVerification: () => unwrapMessage(http.post<ApiResponse>("/profile/resend-verification")),
  sessions: () => unwrap(http.get<ApiResponse<Session[]>>("/profile/sessions")),
  revokeSession: (id: string) => unwrapMessage(http.delete<ApiResponse>(`/profile/sessions/${id}`)),
  revokeOtherSessions: () => unwrapMessage(http.post<ApiResponse>("/profile/sessions/revoke-others")),
};
