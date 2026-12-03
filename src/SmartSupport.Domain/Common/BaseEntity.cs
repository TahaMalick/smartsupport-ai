namespace SmartSupport.Domain.Common;

public abstract class BaseEntity
{
    /// <summary>Version 7 GUIDs are time-ordered, which keeps index fragmentation low.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
}

/// <summary>Timestamps are set automatically by the persistence interceptor (UTC).</summary>
public interface IAuditable
{
    DateTime CreatedAt { get; set; }
    DateTime? UpdatedAt { get; set; }
}

/// <summary>Deletes are converted to updates; a global query filter hides deleted rows.</summary>
public interface ISoftDelete
{
    bool IsDeleted { get; set; }
    DateTime? DeletedAt { get; set; }
}

/// <summary>
/// Marks a row as owned by one organization (tenant). The persistence layer:
/// 1. stamps OrganizationId from the authenticated user's token on insert,
/// 2. rejects writes to rows of another tenant,
/// 3. applies a global query filter so reads only ever return the caller's tenant.
/// </summary>
public interface ITenantEntity
{
    Guid OrganizationId { get; set; }
}

public abstract class AuditableEntity : BaseEntity, IAuditable
{
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public abstract class TenantEntity : AuditableEntity, ITenantEntity
{
    public Guid OrganizationId { get; set; }
}
