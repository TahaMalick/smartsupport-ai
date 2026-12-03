using SmartSupport.Domain.Common;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Domain.Entities;

/// <summary>A tenant: one business using SmartSupport AI.</summary>
public class Organization : AuditableEntity, ISoftDelete
{
    public string Name { get; set; } = string.Empty;

    /// <summary>URL-safe unique identifier used by the public help center and customer portal.</summary>
    public string Slug { get; set; } = string.Empty;

    public string? Website { get; set; }
    public string? LogoUrl { get; set; }
    public string? Industry { get; set; }
    public string? CompanySize { get; set; }
    public OrganizationStatus Status { get; set; } = OrganizationStatus.Active;
    public DateTime? OnboardingCompletedAt { get; set; }

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }

    public OrganizationSettings? Settings { get; set; }
    public Subscription? Subscription { get; set; }
    public ICollection<ApplicationUser> Users { get; set; } = [];

    public bool IsActive => Status == OrganizationStatus.Active && !IsDeleted;
}

/// <summary>Per-tenant configuration (1:1 with Organization).</summary>
public class OrganizationSettings : TenantEntity
{
    public string TimeZone { get; set; } = "UTC";
    public string? SupportEmail { get; set; }
    public string PrimaryColor { get; set; } = "#4F46E5";
    public string TicketPrefix { get; set; } = "SS";

    public bool AiChatbotEnabled { get; set; } = true;
    public string AiAssistantName { get; set; } = "Smart Assistant";
    public string? AiGreeting { get; set; }

    /// <summary>
    /// Minimum cosine similarity (0-1) between the question and a knowledge chunk before the bot uses it.
    /// 0.35 suits OpenAI text-embedding-3 models; below it the bot offers a human instead of guessing.
    /// </summary>
    public double AiMinRelevanceScore { get; set; } = 0.35;

    public bool AutoAssignTickets { get; set; }
    public bool HelpCenterEnabled { get; set; } = true;
    public bool CustomerSignupEnabled { get; set; } = true;
}

/// <summary>SLA targets per ticket priority, per tenant.</summary>
public class SlaPolicy : TenantEntity
{
    public TicketPriority Priority { get; set; }
    public int FirstResponseMinutes { get; set; }
    public int ResolutionMinutes { get; set; }
}

/// <summary>Platform-wide subscription plan (not tenant scoped).</summary>
public class Plan : AuditableEntity
{
    public string Name { get; set; } = string.Empty;
    public PlanTier Tier { get; set; }
    public string? Description { get; set; }
    public decimal MonthlyPrice { get; set; }
    public string Currency { get; set; } = "USD";
    public int SortOrder { get; set; }

    /// <summary>Null means unlimited.</summary>
    public int? MaxAgents { get; set; }
    public int? MaxTicketsPerMonth { get; set; }
    public long? MaxAiTokensPerMonth { get; set; }
    public int? MaxDocuments { get; set; }
    public int? MaxStorageMb { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>The organization's current subscription (1:1). History lives in BillingRecords.</summary>
public class Subscription : TenantEntity
{
    public Guid PlanId { get; set; }
    public Plan? Plan { get; set; }
    public Organization? Organization { get; set; }
    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Active;
    public DateTime CurrentPeriodStart { get; set; }
    public DateTime CurrentPeriodEnd { get; set; }
    public bool CancelAtPeriodEnd { get; set; }

    /// <summary>Payment-provider references only. Card data is never stored.</summary>
    public string? ExternalCustomerId { get; set; }
    public string? ExternalSubscriptionId { get; set; }
}

public class BillingRecord : TenantEntity
{
    public Guid SubscriptionId { get; set; }
    public Guid PlanId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "USD";
    public BillingStatus Status { get; set; }
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public DateTime? PaidAt { get; set; }
    public string? ExternalInvoiceId { get; set; }
}
