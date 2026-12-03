import type { AssistantCitation } from "./ai";
import type { Person, TicketChannel } from "./tickets";

// Mirrors SmartSupport.Application.Features.Conversations, Analytics (team) and Billing DTOs.

export type ConversationStatus = "Bot" | "WaitingForAgent" | "WithAgent" | "Closed";
export type ChatMessageRole = "User" | "Assistant" | "Agent" | "System";

export const CONVERSATION_STATUS_LABELS: Record<ConversationStatus, string> = {
  Bot: "With AI assistant",
  WaitingForAgent: "Waiting for an agent",
  WithAgent: "With an agent",
  Closed: "Closed",
};

export interface ChatMessage {
  id: string;
  conversationId: string;
  sender?: Person;
  role: ChatMessageRole;
  content: string;
  createdAt: string;
  /** Knowledge sources an assistant answer was grounded on. */
  citations?: AssistantCitation[];
  /** Customer rating of an assistant answer: 1 helpful, -1 not helpful. */
  feedback?: number;
  model?: string;
}

export interface ConversationSummary {
  id: string;
  title?: string;
  status: ConversationStatus;
  channel: TicketChannel;
  customer?: Person;
  assignedAgent?: Person;
  lastMessagePreview?: string;
  lastMessageAt?: string;
  createdAt: string;
  closedAt?: string;
  ticketId?: string;
  messageCount: number;
}

export interface ConversationDetail {
  conversation: ConversationSummary;
  messages: ChatMessage[];
}

export interface TypingEvent {
  conversationId: string;
  userId: string;
  name: string;
  isStaff: boolean;
  isTyping: boolean;
}

export interface AgentStats {
  agentId: string;
  name: string;
  avatarUrl?: string;
  role: string;
  status: "Online" | "Away" | "Busy" | "Offline";
  activeTickets: number;
  assignedInPeriod: number;
  resolvedInPeriod: number;
  avgFirstResponseMinutes?: number;
  avgResolutionMinutes?: number;
  slaCompliancePercent?: number;
  csatAverage?: number;
  csatResponses: number;
  chatsHandled: number;
}

export interface TeamPerformance {
  days: number;
  agents: AgentStats[];
}

export interface UsageMeter {
  key: string;
  label: string;
  used: number;
  limit?: number;
}

export interface SubscriptionDetail {
  plan: import("./models").Plan;
  status: import("./models").SubscriptionStatus;
  currentPeriodStart: string;
  currentPeriodEnd: string;
  cancelAtPeriodEnd: boolean;
  paymentProvider: string;
  usage: UsageMeter[];
}

export interface Invoice {
  id: string;
  invoiceNumber: string;
  planName: string;
  amount: number;
  currency: string;
  status: "Draft" | "Open" | "Paid" | "Void" | "Failed";
  periodStart: string;
  periodEnd: string;
  paidAt?: string;
  createdAt: string;
}
