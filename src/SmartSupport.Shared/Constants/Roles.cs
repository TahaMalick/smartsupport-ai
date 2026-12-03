namespace SmartSupport.Shared.Constants;

public static class Roles
{
    public const string SuperAdmin = "SuperAdmin";
    public const string BusinessAdmin = "BusinessAdmin";
    public const string SupportAgent = "SupportAgent";
    public const string Customer = "Customer";

    public static readonly IReadOnlyList<string> All = [SuperAdmin, BusinessAdmin, SupportAgent, Customer];

    /// <summary>Roles a Business Admin may assign inside their own organization.</summary>
    public static readonly IReadOnlyList<string> TenantAssignable = [BusinessAdmin, SupportAgent, Customer];

    /// <summary>Roles that count as "seats" against the plan's agent limit.</summary>
    public static readonly IReadOnlyList<string> Staff = [BusinessAdmin, SupportAgent];
}

public static class Policies
{
    public const string SuperAdmin = "RequireSuperAdmin";
    public const string BusinessAdmin = "RequireBusinessAdmin";
    public const string Staff = "RequireStaff";
    public const string TenantMember = "RequireTenantMember";
}

public static class CustomClaims
{
    public const string Subject = "sub";
    public const string Email = "email";
    public const string Name = "name";
    public const string Role = "role";
    public const string OrganizationId = "org_id";
    public const string SessionId = "sid";
}

public static class RateLimitPolicies
{
    public const string Auth = "auth";

    /// <summary>AI endpoints (each call costs tokens): per signed-in user.</summary>
    public const string Ai = "ai";
}
