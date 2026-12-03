namespace SmartSupport.Application.Common;

public sealed class AppOptions
{
    public const string SectionName = "App";

    public string Name { get; set; } = "SmartSupport AI";

    /// <summary>Base URL of the React app, used to build links in emails.</summary>
    public string FrontendBaseUrl { get; set; } = "http://localhost:5173";

    /// <summary>When true, users must confirm their email before they can sign in.</summary>
    public bool RequireConfirmedEmail { get; set; }

    public int InvitationExpiryDays { get; set; } = 7;
}
