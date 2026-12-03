import { http, unwrap, unwrapMessage } from "@/services/http";
import type { ApiResponse } from "@/types/api";
import type { AuthResponse, InvitationPreview } from "@/types/models";

export interface LoginInput {
  email: string;
  password: string;
}

export interface RegisterOrganizationInput {
  organizationName: string;
  organizationSlug: string;
  firstName: string;
  lastName: string;
  email: string;
  password: string;
}

export interface RegisterCustomerInput {
  organizationSlug: string;
  firstName: string;
  lastName: string;
  email: string;
  password: string;
}

export interface AcceptInvitationInput {
  token: string;
  firstName: string;
  lastName: string;
  password: string;
}

export const authApi = {
  login: (input: LoginInput) => unwrap(http.post<ApiResponse<AuthResponse>>("/auth/login", input)),
  registerOrganization: (input: RegisterOrganizationInput) =>
    unwrap(http.post<ApiResponse<AuthResponse>>("/auth/register-organization", input)),
  registerCustomer: (input: RegisterCustomerInput) =>
    unwrap(http.post<ApiResponse<AuthResponse>>("/auth/register-customer", input)),
  logout: () => unwrapMessage(http.post<ApiResponse>("/auth/logout")),
  forgotPassword: (email: string) => unwrapMessage(http.post<ApiResponse>("/auth/forgot-password", { email })),
  resetPassword: (input: { email: string; token: string; newPassword: string }) =>
    unwrapMessage(http.post<ApiResponse>("/auth/reset-password", input)),
  confirmEmail: (input: { userId: string; token: string }) =>
    unwrapMessage(http.post<ApiResponse>("/auth/confirm-email", input)),
  previewInvitation: (token: string) =>
    unwrap(http.get<ApiResponse<InvitationPreview>>(`/auth/invitations/${encodeURIComponent(token)}`)),
  acceptInvitation: (input: AcceptInvitationInput) =>
    unwrap(http.post<ApiResponse<AuthResponse>>("/auth/accept-invitation", input)),
};
