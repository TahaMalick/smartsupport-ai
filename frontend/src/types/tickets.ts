// Mirrors SmartSupport.Application.Features.Tickets / Taxonomy / Team / Notifications / Analytics DTOs.

export type TicketStatus = "Open" | "InProgress" | "Pending" | "Resolved" | "Closed";
export type TicketPriority = "Low" | "Medium" | "High" | "Urgent";
export type TicketChannel = "Web" | "Email" | "Chat" | "Api";
export type SlaState = "None" | "OnTrack" | "AtRisk" | "Breached" | "Met";
export type MessageAuthorType = "Customer" | "Agent" | "System" | "AI";
export type AgentStatus = "Online" | "Away" | "Busy" | "Offline";

export const TICKET_STATUSES: TicketStatus[] = ["Open", "InProgress", "Pending", "Resolved", "Closed"];
export const TICKET_PRIORITIES: TicketPriority[] = ["Urgent", "High", "Medium", "Low"];

export const STATUS_LABELS: Record<TicketStatus, string> = {
  Open: "Open",
  InProgress: "In progress",
  Pending: "Waiting on customer",
  Resolved: "Resolved",
  Closed: "Closed",
};

export interface Tag {
  id: string;
  name: string;
  color?: string;
}

export interface Person {
  id: string;
  name: string;
  email?: string;
  avatarUrl?: string;
}

export interface TicketListItem {
  id: string;
  number: number;
  reference: string;
  subject: string;
  status: TicketStatus;
  priority: TicketPriority;
  channel: TicketChannel;
  categoryId?: string;
  categoryName?: string;
  categoryColor?: string;
  customer: Person;
  assignedAgent?: Person;
  tags: Tag[];
  messageCount: number;
  createdAt: string;
  updatedAt?: string;
  firstResponseDueAt?: string;
  resolutionDueAt?: string;
  sla: SlaState;
  nextDueAt?: string;
  isArchived: boolean;
}

export interface TicketAttachment {
  id: string;
  messageId?: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  createdAt: string;
}

export interface TicketMessage {
  id: string;
  author?: Person;
  authorType: MessageAuthorType;
  body: string;
  isInternalNote: boolean;
  createdAt: string;
  attachments: TicketAttachment[];
}

export interface TicketDetail {
  ticket: TicketListItem;
  description: string;
  firstRespondedAt?: string;
  resolvedAt?: string;
  closedAt?: string;
  attachments: TicketAttachment[];
  messages: TicketMessage[];
  feedback?: { rating: number; comment?: string; createdAt: string };
}

export interface TicketHistoryEntry {
  id: string;
  actorName?: string;
  action: string;
  field?: string;
  oldValue?: string;
  newValue?: string;
  createdAt: string;
}

export interface Category {
  id: string;
  name: string;
  description?: string;
  color?: string;
  ticketCount: number;
}

export interface TagAdmin extends Tag {
  ticketCount: number;
}

export interface SlaPolicy {
  priority: TicketPriority;
  firstResponseMinutes: number;
  resolutionMinutes: number;
}

export interface Agent {
  id: string;
  name: string;
  email?: string;
  avatarUrl?: string;
  role: string;
  status: AgentStatus;
  activeTickets: number;
}

export interface CustomerSummary {
  id: string;
  name: string;
  email?: string;
  avatarUrl?: string;
  ticketCount: number;
  createdAt: string;
}

export type NotificationType =
  | "TicketCreated"
  | "TicketAssigned"
  | "TicketReplied"
  | "TicketStatusChanged"
  | "AiHandoff"
  | "Mention"
  | "System"
  | "ChatWaiting";

export interface AppNotification {
  id: string;
  type: NotificationType;
  title: string;
  message: string;
  link?: string;
  isRead: boolean;
  createdAt: string;
}

export interface DashboardAnalytics {
  totalTickets: number;
  openTickets: number;
  pendingTickets: number;
  resolvedTickets: number;
  statusDistribution: { status: TicketStatus; count: number }[];
  avgFirstResponseMinutes?: number;
  avgResolutionMinutes?: number;
  csatAverage?: number;
  csatResponses: number;
  slaCompliancePercent?: number;
  aiResolutionRatePercent?: number;
  conversationsLast30Days: number;
  volume: { date: string; created: number; resolved: number }[];
  agentPerformance: {
    agentId: string;
    name: string;
    avatarUrl?: string;
    activeTickets: number;
    resolvedLast30Days: number;
    avgFirstResponseMinutes?: number;
    avgResolutionMinutes?: number;
  }[];
}
