using SmartSupport.Domain.Common;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Domain.Entities;

/// <summary>A chat session: starts with the AI bot and can be handed off to a human agent.</summary>
public class Conversation : TenantEntity
{
    public Guid? CustomerId { get; set; }
    public ApplicationUser? Customer { get; set; }

    /// <summary>Anonymous widget visitors are tracked by an opaque id instead of a user.</summary>
    public string? VisitorId { get; set; }

    public Guid? AssignedAgentId { get; set; }
    public ApplicationUser? AssignedAgent { get; set; }

    public string? Title { get; set; }
    public ConversationStatus Status { get; set; } = ConversationStatus.Bot;
    public TicketChannel Channel { get; set; } = TicketChannel.Chat;

    public DateTime? LastMessageAt { get; set; }
    public DateTime? HandedOffAt { get; set; }
    public string? HandoffReason { get; set; }
    public DateTime? ClosedAt { get; set; }

    /// <summary>True when the bot resolved the conversation without a human.</summary>
    public bool ResolvedByAi { get; set; }

    public ICollection<ChatMessage> Messages { get; set; } = [];
}

public class ChatMessage : TenantEntity
{
    public Guid ConversationId { get; set; }
    public Guid? SenderId { get; set; }
    public ChatMessageRole Role { get; set; }
    public string Content { get; set; } = string.Empty;

    /// <summary>JSON array of {documentId, chunkId, title, score} the answer was grounded on.</summary>
    public string? CitationsJson { get; set; }

    public string? Model { get; set; }
    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }

    /// <summary>+1 helpful, -1 not helpful, null = no feedback.</summary>
    public short? Feedback { get; set; }
}
