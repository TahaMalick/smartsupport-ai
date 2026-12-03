using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Application.Features.Organizations;

/// <summary>The caller's own organization. The tenant always comes from the token, never from input.</summary>
public interface IOrganizationService
{
    Task<OrganizationDto> GetCurrentAsync(CancellationToken ct = default);
    Task<OrganizationOverviewDto> GetOverviewAsync(CancellationToken ct = default);
    Task<OrganizationDto> UpdateAsync(UpdateOrganizationRequest request, CancellationToken ct = default);
    Task<OrganizationDto> CompleteOnboardingAsync(CompleteOnboardingRequest request, CancellationToken ct = default);
    Task<OrganizationSettingsDto> GetSettingsAsync(CancellationToken ct = default);
    Task<OrganizationSettingsDto> UpdateSettingsAsync(UpdateOrganizationSettingsRequest request, CancellationToken ct = default);
    Task<PublicOrganizationDto> GetPublicAsync(string slug, CancellationToken ct = default);
}

internal sealed class OrganizationService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IAuditService audit,
    TimeProvider clock) : IOrganizationService
{
    public async Task<OrganizationDto> GetCurrentAsync(CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        return await db.Organizations.AsNoTracking()
                   .Where(o => o.Id == orgId)
                   .Select(o => new OrganizationDto(
                       o.Id, o.Name, o.Slug, o.Website, o.LogoUrl, o.Industry, o.CompanySize, o.Status,
                       o.OnboardingCompletedAt != null, o.CreatedAt,
                       o.Subscription == null
                           ? null
                           : new SubscriptionSummaryDto(
                               o.Subscription.PlanId, o.Subscription.Plan!.Name, o.Subscription.Plan.Tier,
                               o.Subscription.Status, o.Subscription.CurrentPeriodEnd, o.Subscription.Plan.MaxAgents,
                               o.Subscription.Plan.MaxTicketsPerMonth, o.Subscription.Plan.MaxAiTokensPerMonth)))
                   .FirstOrDefaultAsync(ct)
               ?? throw NotFoundException.For("Organization", orgId);
    }

    public async Task<OrganizationOverviewDto> GetOverviewAsync(CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        var org = await GetCurrentAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;

        var membersByRole = await (
                from u in db.Users
                where u.OrganizationId == orgId && u.IsActive
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                group r by r.Name into g
                select new { Role = g.Key!, Count = g.Count() })
            .ToListAsync(ct);

        var totalMembers = await db.Users.CountAsync(u => u.OrganizationId == orgId, ct);
        var activeMembers = await db.Users.CountAsync(u => u.OrganizationId == orgId && u.IsActive, ct);
        var pendingInvitations = await db.Invitations
            .CountAsync(i => i.Status == InvitationStatus.Pending && i.ExpiresAt > now, ct);

        var totalTickets = await db.Tickets.CountAsync(ct);
        var openTickets = await db.Tickets.CountAsync(t =>
            t.Status == TicketStatus.Open || t.Status == TicketStatus.InProgress || t.Status == TicketStatus.Pending, ct);
        var conversations = await db.Conversations.CountAsync(ct);
        var documents = await db.KnowledgeDocuments.CountAsync(ct);

        var activity = await db.AuditLogs.AsNoTracking()
            .OrderByDescending(a => a.CreatedAt)
            .Take(10)
            .Select(a => new { a.Id, a.Action, a.EntityName, a.CreatedAt, a.UserId })
            .ToListAsync(ct);

        var actorIds = activity.Where(a => a.UserId != null).Select(a => a.UserId!.Value).Distinct().ToList();
        var actors = await db.Users.AsNoTracking()
            .Where(u => actorIds.Contains(u.Id))
            .Select(u => new { u.Id, Name = u.FirstName + " " + u.LastName })
            .ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        return new OrganizationOverviewDto(
            org.Name,
            org.Subscription?.PlanName,
            org.Subscription?.MaxAgents,
            membersByRole.Where(r => Roles.Staff.Contains(r.Role)).Sum(r => r.Count),
            totalMembers,
            activeMembers,
            pendingInvitations,
            membersByRole.Select(r => new RoleCountDto(r.Role, r.Count)).OrderBy(r => r.Role).ToList(),
            totalTickets,
            openTickets,
            conversations,
            documents,
            activity.Select(a => new ActivityDto(a.Id, a.Action,
                a.UserId is { } id && actors.TryGetValue(id, out var name) ? name : null,
                a.EntityName, a.CreatedAt)).ToList());
    }

    public async Task<OrganizationDto> UpdateAsync(UpdateOrganizationRequest request, CancellationToken ct = default)
    {
        var org = await LoadOrganizationAsync(ct);
        org.Name = request.Name.Trim();
        org.Website = NullIfEmpty(request.Website);
        org.LogoUrl = NullIfEmpty(request.LogoUrl);
        org.Industry = NullIfEmpty(request.Industry);
        org.CompanySize = NullIfEmpty(request.CompanySize);
        audit.Record("organization.updated", nameof(Organization), org.Id.ToString());
        await db.SaveChangesAsync(ct);
        return await GetCurrentAsync(ct);
    }

    public async Task<OrganizationDto> CompleteOnboardingAsync(CompleteOnboardingRequest request, CancellationToken ct = default)
    {
        var org = await LoadOrganizationAsync(ct);
        var settings = await LoadSettingsAsync(ct);

        org.Industry = NullIfEmpty(request.Industry) ?? org.Industry;
        org.CompanySize = NullIfEmpty(request.CompanySize) ?? org.CompanySize;
        org.Website = NullIfEmpty(request.Website) ?? org.Website;
        org.OnboardingCompletedAt ??= clock.GetUtcNow().UtcDateTime;

        if (!string.IsNullOrWhiteSpace(request.SupportEmail)) settings.SupportEmail = request.SupportEmail.Trim();
        if (!string.IsNullOrWhiteSpace(request.TimeZone)) settings.TimeZone = request.TimeZone;
        if (!string.IsNullOrWhiteSpace(request.AiAssistantName)) settings.AiAssistantName = request.AiAssistantName.Trim();

        audit.Record("organization.onboarding_completed", nameof(Organization), org.Id.ToString());
        await db.SaveChangesAsync(ct);
        return await GetCurrentAsync(ct);
    }

    public async Task<OrganizationSettingsDto> GetSettingsAsync(CancellationToken ct = default) =>
        ToDto(await LoadSettingsAsync(ct, tracking: false));

    public async Task<OrganizationSettingsDto> UpdateSettingsAsync(UpdateOrganizationSettingsRequest r, CancellationToken ct = default)
    {
        var s = await LoadSettingsAsync(ct);
        s.TimeZone = r.TimeZone;
        s.SupportEmail = NullIfEmpty(r.SupportEmail);
        s.PrimaryColor = r.PrimaryColor;
        s.TicketPrefix = r.TicketPrefix;
        s.AiChatbotEnabled = r.AiChatbotEnabled;
        s.AiAssistantName = r.AiAssistantName.Trim();
        s.AiGreeting = NullIfEmpty(r.AiGreeting);
        s.AiMinRelevanceScore = r.AiMinRelevanceScore;
        s.AutoAssignTickets = r.AutoAssignTickets;
        s.HelpCenterEnabled = r.HelpCenterEnabled;
        s.CustomerSignupEnabled = r.CustomerSignupEnabled;
        audit.Record("organization.settings_updated", nameof(OrganizationSettings), s.Id.ToString());
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    public async Task<PublicOrganizationDto> GetPublicAsync(string slug, CancellationToken ct = default)
    {
        var normalized = slug.Trim().ToLowerInvariant();
        // Anonymous endpoint: the tenant filter must be bypassed explicitly and the result is
        // restricted to non-sensitive branding fields.
        var org = await db.Organizations.AsNoTracking().IgnoreQueryFilters([QueryFilters.Tenant])
                      .Where(o => o.Slug == normalized && o.Status == OrganizationStatus.Active)
                      .Select(o => new { o.Id, o.Name, o.Slug, o.LogoUrl })
                      .FirstOrDefaultAsync(ct)
                  ?? throw new NotFoundException("Support portal not found.");

        var s = await db.OrganizationSettings.AsNoTracking().IgnoreQueryFilters([QueryFilters.Tenant])
                    .FirstOrDefaultAsync(x => x.OrganizationId == org.Id, ct)
                ?? new OrganizationSettings();

        return new PublicOrganizationDto(org.Name, org.Slug, org.LogoUrl, s.PrimaryColor, s.HelpCenterEnabled,
            s.CustomerSignupEnabled, s.AiChatbotEnabled, s.AiAssistantName, s.AiGreeting);
    }

    private async Task<Organization> LoadOrganizationAsync(CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        return await db.Organizations.FirstOrDefaultAsync(o => o.Id == orgId, ct)
               ?? throw NotFoundException.For("Organization", orgId);
    }

    private async Task<OrganizationSettings> LoadSettingsAsync(CancellationToken ct, bool tracking = true)
    {
        var orgId = currentUser.RequireOrganizationId();
        var query = tracking ? db.OrganizationSettings : db.OrganizationSettings.AsNoTracking();
        var settings = await query.FirstOrDefaultAsync(s => s.OrganizationId == orgId, ct);
        if (settings is not null) return settings;

        // Self-heal for organizations created before settings existed.
        settings = new OrganizationSettings { OrganizationId = orgId };
        db.OrganizationSettings.Add(settings);
        await db.SaveChangesAsync(ct);
        return settings;
    }

    private static OrganizationSettingsDto ToDto(OrganizationSettings s) => new(
        s.TimeZone, s.SupportEmail, s.PrimaryColor, s.TicketPrefix, s.AiChatbotEnabled, s.AiAssistantName,
        s.AiGreeting, s.AiMinRelevanceScore, s.AutoAssignTickets, s.HelpCenterEnabled, s.CustomerSignupEnabled);

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
