namespace SmartSupport.Domain.Enums;

// Enums are persisted as strings (see AppDbContext.ConfigureConventions) so the
// database stays readable and reordering members never corrupts data.

public enum OrganizationStatus { Active, Suspended }

public enum PlanTier { Free, Starter, Professional, Enterprise }

public enum SubscriptionStatus { Trialing, Active, PastDue, Canceled, Expired }

public enum BillingStatus { Draft, Open, Paid, Void, Failed }

public enum InvitationStatus { Pending, Accepted, Revoked, Expired }

public enum TicketStatus { Open, InProgress, Pending, Resolved, Closed }

public enum TicketPriority { Low, Medium, High, Urgent }

public enum TicketChannel { Web, Email, Chat, Api }

public enum MessageAuthorType { Customer, Agent, System, AI }

public enum ConversationStatus { Bot, WaitingForAgent, WithAgent, Closed }

public enum ChatMessageRole { User, Assistant, Agent, System }

public enum DocumentStatus { Pending, Processing, Indexed, Failed }

public enum DocumentVisibility { Public, Internal }

public enum NotificationType
{
    TicketCreated,
    TicketAssigned,
    TicketReplied,
    TicketStatusChanged,
    AiHandoff,
    Mention,
    System,
    ChatWaiting
}

public enum AgentStatus { Online, Away, Busy, Offline }

public enum AiOperation { Chat, Embedding, Classification, Sentiment, Summarization }
