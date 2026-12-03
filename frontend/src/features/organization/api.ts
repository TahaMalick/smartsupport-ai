import { http, unwrap } from "@/services/http";
import type { ApiResponse } from "@/types/api";
import type {
  Organization,
  OrganizationOverview,
  OrganizationSettings,
  Plan,
  PublicOrganization,
} from "@/types/models";

export interface UpdateOrganizationInput {
  name: string;
  website?: string;
  logoUrl?: string;
  industry?: string;
  companySize?: string;
}

export interface CompleteOnboardingInput {
  industry?: string;
  companySize?: string;
  website?: string;
  supportEmail?: string;
  timeZone?: string;
  aiAssistantName?: string;
}

export const organizationKeys = {
  current: ["organization"] as const,
  overview: ["organization", "overview"] as const,
  settings: ["organization", "settings"] as const,
  public: (slug: string) => ["public-organization", slug] as const,
  plans: ["plans"] as const,
};

export const organizationApi = {
  current: () => unwrap(http.get<ApiResponse<Organization>>("/organization")),
  overview: () => unwrap(http.get<ApiResponse<OrganizationOverview>>("/organization/overview")),
  update: (input: UpdateOrganizationInput) => unwrap(http.put<ApiResponse<Organization>>("/organization", input)),
  completeOnboarding: (input: CompleteOnboardingInput) =>
    unwrap(http.post<ApiResponse<Organization>>("/organization/onboarding", input)),
  settings: () => unwrap(http.get<ApiResponse<OrganizationSettings>>("/organization/settings")),
  updateSettings: (input: OrganizationSettings) =>
    unwrap(http.put<ApiResponse<OrganizationSettings>>("/organization/settings", input)),
  publicBySlug: (slug: string) =>
    unwrap(http.get<ApiResponse<PublicOrganization>>(`/public/organizations/${encodeURIComponent(slug)}`)),
  plans: () => unwrap(http.get<ApiResponse<Plan[]>>("/public/plans")),
};

export const INDUSTRIES = [
  "SaaS / Software",
  "E-commerce",
  "Financial services",
  "Healthcare",
  "Education",
  "Travel & hospitality",
  "Telecommunications",
  "Other",
];

export const COMPANY_SIZES = ["1-10", "11-50", "51-200", "201-1000", "1000+"];

export function timeZones(): string[] {
  try {
    return Intl.supportedValuesOf("timeZone");
  } catch {
    return ["UTC"];
  }
}
