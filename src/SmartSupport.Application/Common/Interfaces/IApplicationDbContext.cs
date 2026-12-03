using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using SmartSupport.Domain.Entities;

namespace SmartSupport.Application.Common.Interfaces;

/// <summary>
/// Application-facing view of the database. EF Core's DbSet already is a repository +
/// unit of work, so features query it directly instead of through generic repositories.
/// Every tenant-owned set is automatically filtered to the caller's organization.
/// </summary>
public interface IApplicationDbContext
{
    DbSet<Organization> Organizations { get; }
    DbSet<OrganizationSettings> OrganizationSettings { get; }
    DbSet<SlaPolicy> SlaPolicies { get; }
    DbSet<Plan> Plans { get; }
    DbSet<Subscription> Subscriptions { get; }
    DbSet<BillingRecord> BillingRecords { get; }

    DbSet<ApplicationUser> Users { get; }
    DbSet<ApplicationRole> Roles { get; }
    DbSet<IdentityUserRole<Guid>> UserRoles { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<Invitation> Invitations { get; }

    DbSet<Ticket> Tickets { get; }
    DbSet<TicketCategory> TicketCategories { get; }
    DbSet<Tag> Tags { get; }
    DbSet<TicketTag> TicketTags { get; }
    DbSet<TicketMessage> TicketMessages { get; }
    DbSet<TicketAttachment> TicketAttachments { get; }
    DbSet<TicketHistory> TicketHistory { get; }
    DbSet<TicketCounter> TicketCounters { get; }

    DbSet<Conversation> Conversations { get; }
    DbSet<ChatMessage> ChatMessages { get; }

    DbSet<KnowledgeDocument> KnowledgeDocuments { get; }
    DbSet<DocumentCategory> DocumentCategories { get; }
    DbSet<DocumentChunk> DocumentChunks { get; }

    DbSet<Notification> Notifications { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<AgentAvailability> AgentAvailability { get; }
    DbSet<CustomerFeedback> CustomerFeedback { get; }
    DbSet<AIUsageLog> AIUsageLogs { get; }

    DatabaseFacade Database { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Names of the EF Core named query filters, for selective IgnoreQueryFilters([...]).</summary>
public static class QueryFilters
{
    public const string Tenant = "Tenant";
    public const string SoftDelete = "SoftDelete";
}
