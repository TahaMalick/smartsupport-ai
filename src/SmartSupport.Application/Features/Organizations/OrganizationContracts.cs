using FluentValidation;
using SmartSupport.Application.Common.Validation;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Application.Features.Organizations;

public sealed record OrganizationDto(
    Guid Id,
    string Name,
    string Slug,
    string? Website,
    string? LogoUrl,
    string? Industry,
    string? CompanySize,
    OrganizationStatus Status,
    bool OnboardingCompleted,
    DateTime CreatedAt,
    SubscriptionSummaryDto? Subscription);

public sealed record SubscriptionSummaryDto(
    Guid PlanId,
    string PlanName,
    PlanTier Tier,
    SubscriptionStatus Status,
    DateTime CurrentPeriodEnd,
    int? MaxAgents,
    int? MaxTicketsPerMonth,
    long? MaxAiTokensPerMonth);

public sealed record RoleCountDto(string Role, int Count);

public sealed record ActivityDto(Guid Id, string Action, string? ActorName, string? EntityName, DateTime CreatedAt);

/// <summary>Live dashboard figures for the caller's organization. Every value is computed from data.</summary>
public sealed record OrganizationOverviewDto(
    string OrganizationName,
    string? PlanName,
    int? MaxAgents,
    int StaffSeatsUsed,
    int TotalMembers,
    int ActiveMembers,
    int PendingInvitations,
    IReadOnlyList<RoleCountDto> MembersByRole,
    int TotalTickets,
    int OpenTickets,
    int Conversations,
    int KnowledgeDocuments,
    IReadOnlyList<ActivityDto> RecentActivity);

/// <summary>Public, unauthenticated view used by the customer portal and help center.</summary>
public sealed record PublicOrganizationDto(
    string Name,
    string Slug,
    string? LogoUrl,
    string PrimaryColor,
    bool HelpCenterEnabled,
    bool CustomerSignupEnabled,
    bool AiChatbotEnabled,
    string AiAssistantName,
    string? AiGreeting);

public sealed record OrganizationSettingsDto(
    string TimeZone,
    string? SupportEmail,
    string PrimaryColor,
    string TicketPrefix,
    bool AiChatbotEnabled,
    string AiAssistantName,
    string? AiGreeting,
    double AiMinRelevanceScore,
    bool AutoAssignTickets,
    bool HelpCenterEnabled,
    bool CustomerSignupEnabled);

public sealed record UpdateOrganizationRequest(string Name, string? Website, string? LogoUrl, string? Industry, string? CompanySize);

public sealed record CompleteOnboardingRequest(
    string? Industry,
    string? CompanySize,
    string? Website,
    string? SupportEmail,
    string? TimeZone,
    string? AiAssistantName);

public sealed record UpdateOrganizationSettingsRequest(
    string TimeZone,
    string? SupportEmail,
    string PrimaryColor,
    string TicketPrefix,
    bool AiChatbotEnabled,
    string AiAssistantName,
    string? AiGreeting,
    double AiMinRelevanceScore,
    bool AutoAssignTickets,
    bool HelpCenterEnabled,
    bool CustomerSignupEnabled);

public sealed class UpdateOrganizationRequestValidator : AbstractValidator<UpdateOrganizationRequest>
{
    public UpdateOrganizationRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().Length(2, 100);
        RuleFor(x => x.Website).OptionalUrl();
        RuleFor(x => x.LogoUrl).OptionalUrl();
        RuleFor(x => x.Industry).MaximumLength(100);
        RuleFor(x => x.CompanySize).MaximumLength(32);
    }
}

public sealed class CompleteOnboardingRequestValidator : AbstractValidator<CompleteOnboardingRequest>
{
    public CompleteOnboardingRequestValidator()
    {
        RuleFor(x => x.Industry).MaximumLength(100);
        RuleFor(x => x.CompanySize).MaximumLength(32);
        RuleFor(x => x.Website).OptionalUrl();
        RuleFor(x => x.SupportEmail!).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrWhiteSpace(x.SupportEmail));
        RuleFor(x => x.TimeZone).OptionalTimeZone();
        RuleFor(x => x.AiAssistantName).MaximumLength(64);
    }
}

public sealed class UpdateOrganizationSettingsRequestValidator : AbstractValidator<UpdateOrganizationSettingsRequest>
{
    public UpdateOrganizationSettingsRequestValidator()
    {
        RuleFor(x => x.TimeZone).NotEmpty();
        RuleFor(x => (string?)x.TimeZone).OptionalTimeZone().OverridePropertyName(nameof(UpdateOrganizationSettingsRequest.TimeZone));
        RuleFor(x => x.SupportEmail!).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrWhiteSpace(x.SupportEmail));
        RuleFor(x => (string?)x.PrimaryColor).NotEmpty().HexColor().OverridePropertyName(nameof(UpdateOrganizationSettingsRequest.PrimaryColor));
        RuleFor(x => x.TicketPrefix).NotEmpty().Matches("^[A-Z]{2,6}$").WithMessage("Use 2-6 uppercase letters.");
        RuleFor(x => x.AiAssistantName).NotEmpty().MaximumLength(64);
        RuleFor(x => x.AiGreeting).MaximumLength(500);
        RuleFor(x => x.AiMinRelevanceScore).InclusiveBetween(0, 1);
    }
}
