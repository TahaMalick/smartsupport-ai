// Mirrors the backend DTOs (SmartSupport.Application.Features.*). Enums arrive as strings.

export const ROLES = {
  SuperAdmin: "SuperAdmin",
  BusinessAdmin: "BusinessAdmin",
  SupportAgent: "SupportAgent",
  Customer: "Customer",
} as const;

export type Role = (typeof ROLES)[keyof typeof ROLES];

export const ROLE_LABELS: Record<Role, string> = {
  SuperAdmin: "Super Admin",
  BusinessAdmin: "Admin",
  SupportAgent: "Agent",
  Customer: "Customer",
};

export interface User {
  id: string;
  email: string;
  firstName: string;
  lastName: string;
  fullName: string;
  avatarUrl?: string;
  jobTitle?: string;
  timeZone?: string;
  emailConfirmed: boolean;
  roles: Role[];
  organizationId?: string;
  organizationName?: string;
  organizationSlug?: string;
  onboardingCompleted: boolean;
}

export interface AuthResponse {
  accessToken: string;
  accessTokenExpiresAt: string;
  user: User;
}

export interface Session {
  id: string;
  ipAddress?: string;
  userAgent?: string;
  createdAt: string;
  lastUsedAt?: string;
  expiresAt: string;
  isCurrent: boolean;
}

export type OrganizationStatus = "Active" | "Suspended";
export type PlanTier = "Free" | "Starter" | "Professional" | "Enterprise";
export type SubscriptionStatus = "Trialing" | "Active" | "PastDue" | "Canceled" | "Expired";
export type InvitationStatus = "Pending" | "Accepted" | "Revoked" | "Expired";

export interface SubscriptionSummary {
  planId: string;
  planName: string;
  tier: PlanTier;
  status: SubscriptionStatus;
  currentPeriodEnd: string;
  maxAgents?: number;
  maxTicketsPerMonth?: number;
  maxAiTokensPerMonth?: number;
}

export interface Organization {
  id: string;
  name: string;
  slug: string;
  website?: string;
  logoUrl?: string;
  industry?: string;
  companySize?: string;
  status: OrganizationStatus;
  onboardingCompleted: boolean;
  createdAt: string;
  subscription?: SubscriptionSummary;
}

export interface OrganizationSettings {
  timeZone: string;
  supportEmail?: string;
  primaryColor: string;
  ticketPrefix: string;
  aiChatbotEnabled: boolean;
  aiAssistantName: string;
  aiGreeting?: string;
  aiMinRelevanceScore: number;
  autoAssignTickets: boolean;
  helpCenterEnabled: boolean;
  customerSignupEnabled: boolean;
}

export interface RoleCount {
  role: Role;
  count: number;
}

export interface Activity {
  id: string;
  action: string;
  actorName?: string;
  entityName?: string;
  createdAt: string;
}

export interface OrganizationOverview {
  organizationName: string;
  planName?: string;
  maxAgents?: number;
  staffSeatsUsed: number;
  totalMembers: number;
  activeMembers: number;
  pendingInvitations: number;
  membersByRole: RoleCount[];
  totalTickets: number;
  openTickets: number;
  conversations: number;
  knowledgeDocuments: number;
  recentActivity: Activity[];
}

export interface PublicOrganization {
  name: string;
  slug: string;
  logoUrl?: string;
  primaryColor: string;
  helpCenterEnabled: boolean;
  customerSignupEnabled: boolean;
  aiChatbotEnabled: boolean;
  aiAssistantName: string;
  aiGreeting?: string;
}

export interface TeamMember {
  id: string;
  email: string;
  firstName: string;
  lastName: string;
  avatarUrl?: string;
  jobTitle?: string;
  roles: Role[];
  isActive: boolean;
  emailConfirmed: boolean;
  lastLoginAt?: string;
  createdAt: string;
}

export interface Invitation {
  id: string;
  email: string;
  role: Role;
  status: InvitationStatus;
  expiresAt: string;
  createdAt: string;
  acceptedAt?: string;
}

export interface InvitationPreview {
  organizationName: string;
  email: string;
  role: Role;
  expiresAt: string;
}

export interface Plan {
  id: string;
  name: string;
  tier: PlanTier;
  description?: string;
  monthlyPrice: number;
  currency: string;
  maxAgents?: number;
  maxTicketsPerMonth?: number;
  maxAiTokensPerMonth?: number;
  maxDocuments?: number;
  maxStorageMb?: number;
}

export interface PlatformStats {
  organizations: number;
  activeOrganizations: number;
  users: number;
  tickets: number;
  conversations: number;
  aiTokensThisMonth: number;
}

export interface PlatformOrganization {
  id: string;
  name: string;
  slug: string;
  status: OrganizationStatus;
  planName?: string;
  subscriptionStatus?: SubscriptionStatus;
  userCount: number;
  ticketCount: number;
  createdAt: string;
}
