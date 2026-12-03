using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Shared.Constants;

namespace SmartSupport.API.Services;

/// <summary>
/// Request-scoped identity + tenant resolution from the validated JWT. The tenant is taken from
/// the server-issued org_id claim only; headers, routes and bodies are never consulted.
/// </summary>
public sealed class CurrentUserService(IHttpContextAccessor accessor) : ICurrentUser, ITenantProvider
{
    private bool _tenantOverridden;
    private Guid? _tenantOverride;

    private HttpContext? Http => accessor.HttpContext;
    private System.Security.Claims.ClaimsPrincipal? Principal => Http?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;
    public Guid? UserId => ParseGuid(CustomClaims.Subject);
    public Guid? OrganizationId => ParseGuid(CustomClaims.OrganizationId);
    public Guid? SessionId => ParseGuid(CustomClaims.SessionId);
    public string? Email => Principal?.FindFirst(CustomClaims.Email)?.Value;

    public IReadOnlyList<string> Roles =>
        Principal?.FindAll(CustomClaims.Role).Select(c => c.Value).ToList() ?? [];

    public bool IsInRole(string role) => Principal?.IsInRole(role) == true;

    public string? IpAddress => Http?.Connection.RemoteIpAddress?.ToString();
    public string? UserAgent => Http?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null;

    public Guid RequireUserId() => UserId ?? throw new UnauthorizedException();

    public Guid RequireOrganizationId() =>
        OrganizationId ?? throw new ForbiddenException("This action requires an organization account.");

    // ITenantProvider
    public Guid? TenantId => _tenantOverridden ? _tenantOverride : (IsAuthenticated ? OrganizationId : null);

    public void UseTenant(Guid? tenantId)
    {
        _tenantOverridden = true;
        _tenantOverride = tenantId;
    }

    private Guid? ParseGuid(string claimType) =>
        Guid.TryParse(Principal?.FindFirst(claimType)?.Value, out var value) ? value : null;
}
