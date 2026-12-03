using SmartSupport.Domain.Common;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Domain.Entities;

public class Notification : TenantEntity
{
    public Guid UserId { get; set; }
    public NotificationType Type { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? Link { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
}

/// <summary>Security/audit trail. OrganizationId is null for platform-level events.</summary>
public class AuditLog : BaseEntity
{
    public Guid? OrganizationId { get; set; }
    public Guid? UserId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? EntityName { get; set; }
    public string? EntityId { get; set; }
    public string? DetailsJson { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AgentAvailability : TenantEntity
{
    public Guid UserId { get; set; }
    public AgentStatus Status { get; set; } = AgentStatus.Offline;
    public int MaxConcurrentChats { get; set; } = 5;
    public DateTime? LastSeenAt { get; set; }
}

public class CustomerFeedback : TenantEntity
{
    public Guid? TicketId { get; set; }
    public Guid? ConversationId { get; set; }
    public Guid? CustomerId { get; set; }

    /// <summary>CSAT rating 1..5.</summary>
    public int Rating { get; set; }
    public string? Comment { get; set; }
}

/// <summary>One row per OpenAI call; drives usage limits, billing and AI analytics.</summary>
public class AIUsageLog : TenantEntity
{
    public Guid? UserId { get; set; }
    public Guid? ConversationId { get; set; }
    public AiOperation Operation { get; set; }
    public string Model { get; set; } = string.Empty;
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int TotalTokens { get; set; }
    public decimal EstimatedCostUsd { get; set; }
    public int LatencyMs { get; set; }
    public bool Succeeded { get; set; } = true;
}
