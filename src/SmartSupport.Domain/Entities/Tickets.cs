using SmartSupport.Domain.Common;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Domain.Entities;

public class Ticket : TenantEntity, ISoftDelete
{
    /// <summary>Sequential per organization; displayed as "{TicketPrefix}-{Number:D5}".</summary>
    public int Number { get; set; }

    public string Subject { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public TicketStatus Status { get; set; } = TicketStatus.Open;
    public TicketPriority Priority { get; set; } = TicketPriority.Medium;
    public TicketChannel Channel { get; set; } = TicketChannel.Web;

    public Guid? CategoryId { get; set; }
    public TicketCategory? Category { get; set; }

    public Guid CustomerId { get; set; }
    public ApplicationUser? Customer { get; set; }

    public Guid? AssignedAgentId { get; set; }
    public ApplicationUser? AssignedAgent { get; set; }

    /// <summary>Set when the ticket was created from an AI chat conversation.</summary>
    public Guid? SourceConversationId { get; set; }

    // SLA tracking
    public DateTime? FirstResponseDueAt { get; set; }
    public DateTime? ResolutionDueAt { get; set; }
    public DateTime? FirstRespondedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public bool SlaBreached { get; set; }

    public bool IsArchived { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }

    public ICollection<TicketMessage> Messages { get; set; } = [];
    public ICollection<TicketAttachment> Attachments { get; set; } = [];
    public ICollection<TicketTag> Tags { get; set; } = [];
    public ICollection<TicketHistory> History { get; set; } = [];
}

public class TicketCategory : TenantEntity, ISoftDelete
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Color { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
}

public class Tag : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Color { get; set; }
}

/// <summary>Many-to-many join between tickets and tags (composite key).</summary>
public class TicketTag : ITenantEntity
{
    public Guid TicketId { get; set; }
    public Ticket? Ticket { get; set; }
    public Guid TagId { get; set; }
    public Tag? Tag { get; set; }
    public Guid OrganizationId { get; set; }
}

public class TicketMessage : TenantEntity
{
    public Guid TicketId { get; set; }
    public Guid? AuthorId { get; set; }
    public ApplicationUser? Author { get; set; }
    public MessageAuthorType AuthorType { get; set; }
    public string Body { get; set; } = string.Empty;

    /// <summary>Internal notes are visible to staff only, never to customers.</summary>
    public bool IsInternalNote { get; set; }

    public ICollection<TicketAttachment> Attachments { get; set; } = [];
}

public class TicketAttachment : TenantEntity
{
    public Guid TicketId { get; set; }
    public Guid? MessageId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }

    /// <summary>Opaque storage key (blob path); never a user-supplied path.</summary>
    public string StorageKey { get; set; } = string.Empty;
    public Guid UploadedById { get; set; }
}

/// <summary>Immutable change log for a ticket (status, priority, assignment, ...).</summary>
public class TicketHistory : TenantEntity
{
    public Guid TicketId { get; set; }
    public Guid? ActorId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? Field { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
}

/// <summary>Per-tenant counter used to allocate ticket numbers atomically.</summary>
public class TicketCounter
{
    public Guid OrganizationId { get; set; }
    public int LastNumber { get; set; }
}
