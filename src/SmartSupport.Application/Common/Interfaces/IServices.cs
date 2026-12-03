using SmartSupport.Domain.Entities;

namespace SmartSupport.Application.Common.Interfaces;

/// <summary>Who is calling. Populated from the validated JWT only — never from request bodies.</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
    Guid? OrganizationId { get; }
    Guid? SessionId { get; }
    string? Email { get; }
    IReadOnlyList<string> Roles { get; }
    bool IsAuthenticated { get; }
    bool IsInRole(string role);
    string? IpAddress { get; }
    string? UserAgent { get; }

    /// <summary>Returns UserId or throws UnauthorizedException.</summary>
    Guid RequireUserId();

    /// <summary>Returns OrganizationId or throws ForbiddenException.</summary>
    Guid RequireOrganizationId();
}

/// <summary>
/// The tenant used by EF Core query filters and the save interceptor.
/// Defaults to the org_id claim; background jobs may set it explicitly via <see cref="UseTenant"/>.
/// </summary>
public interface ITenantProvider
{
    Guid? TenantId { get; }
    bool HasTenant => TenantId.HasValue;

    /// <summary>Overrides the tenant for the current scope (background processing, seeding).</summary>
    void UseTenant(Guid? tenantId);
}

public sealed record AccessToken(string Token, DateTime ExpiresAt);

public interface ITokenService
{
    AccessToken CreateAccessToken(ApplicationUser user, IEnumerable<string> roles, Guid sessionId);

    /// <summary>Cryptographically random, URL-safe opaque token.</summary>
    string GenerateOpaqueToken();

    /// <summary>SHA-256 hex digest; only hashes are persisted.</summary>
    string HashToken(string token);

    TimeSpan RefreshTokenLifetime { get; }
    TimeSpan AccessTokenLifetime { get; }
}

/// <summary>
/// Short-lived deny-list of revoked sessions so access tokens of a revoked session stop working
/// immediately instead of at expiry. Backed by Redis (or memory in development).
/// </summary>
public interface ISessionRevocationStore
{
    Task RevokeAsync(Guid sessionId, CancellationToken ct = default);
    Task<bool> IsRevokedAsync(Guid sessionId, CancellationToken ct = default);
}

public sealed record EmailMessage(string To, string Subject, string HtmlBody, string? TextBody = null);

/// <summary>Provider-agnostic email abstraction (SMTP, SendGrid, Azure Communication Services, ...).</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

public interface IAuditService
{
    /// <summary>Adds an audit entry to the current unit of work (saved with the caller's SaveChanges).</summary>
    void Record(string action, string? entityName = null, string? entityId = null, object? details = null,
        Guid? organizationId = null, Guid? userId = null);
}
