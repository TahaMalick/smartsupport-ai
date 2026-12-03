using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Features.Auth;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Platform;

public sealed record PlatformOrganizationDto(
    Guid Id,
    string Name,
    string Slug,
    OrganizationStatus Status,
    string? PlanName,
    SubscriptionStatus? SubscriptionStatus,
    int UserCount,
    int TicketCount,
    DateTime CreatedAt);

public sealed record PlatformStatsDto(
    int Organizations,
    int ActiveOrganizations,
    int Users,
    int Tickets,
    int Conversations,
    long AiTokensThisMonth);

public sealed record PlanDto(
    Guid Id,
    string Name,
    PlanTier Tier,
    string? Description,
    decimal MonthlyPrice,
    string Currency,
    int? MaxAgents,
    int? MaxTicketsPerMonth,
    long? MaxAiTokensPerMonth,
    int? MaxDocuments,
    int? MaxStorageMb);

public sealed class OrganizationListQuery : PageQuery
{
    public OrganizationStatus? Status { get; set; }
}

public sealed record SetOrganizationStatusRequest(OrganizationStatus Status, string? Reason);

public sealed class SetOrganizationStatusRequestValidator : AbstractValidator<SetOrganizationStatusRequest>
{
    public SetOrganizationStatusRequestValidator()
    {
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.Reason).MaximumLength(500);
    }
}

/// <summary>
/// Super Admin, platform-wide operations. These queries deliberately bypass the tenant filter;
/// access is restricted to the SuperAdmin policy at the API layer.
/// </summary>
public interface IPlatformService
{
    Task<PagedResult<PlatformOrganizationDto>> ListOrganizationsAsync(OrganizationListQuery query, CancellationToken ct = default);
    Task<PlatformOrganizationDto> GetOrganizationAsync(Guid id, CancellationToken ct = default);
    Task<PlatformOrganizationDto> SetOrganizationStatusAsync(Guid id, SetOrganizationStatusRequest request, CancellationToken ct = default);
    Task<PlatformStatsDto> GetStatsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PlanDto>> GetPlansAsync(CancellationToken ct = default);
}

internal sealed class PlatformService(
    IApplicationDbContext db,
    IAuthService authService,
    IAuditService audit,
    TimeProvider clock) : IPlatformService
{
    public async Task<PagedResult<PlatformOrganizationDto>> ListOrganizationsAsync(OrganizationListQuery query, CancellationToken ct = default)
    {
        var orgs = db.Organizations.AsNoTracking().IgnoreQueryFilters([QueryFilters.Tenant]);
        if (query.Status is { } status) orgs = orgs.Where(o => o.Status == status);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            orgs = orgs.Where(o => o.Name.Contains(term) || o.Slug.Contains(term));
        }

        var page = await orgs.OrderByDescending(o => o.CreatedAt).ToPagedResultAsync(query, ct);
        var items = await EnrichAsync(page.Items, ct);
        return new PagedResult<PlatformOrganizationDto>
        {
            Items = items, Page = page.Page, PageSize = page.PageSize, TotalCount = page.TotalCount
        };
    }

    public async Task<PlatformOrganizationDto> GetOrganizationAsync(Guid id, CancellationToken ct = default)
    {
        var org = await db.Organizations.AsNoTracking().IgnoreQueryFilters([QueryFilters.Tenant])
                      .FirstOrDefaultAsync(o => o.Id == id, ct)
                  ?? throw NotFoundException.For("Organization", id);
        return (await EnrichAsync([org], ct))[0];
    }

    public async Task<PlatformOrganizationDto> SetOrganizationStatusAsync(Guid id, SetOrganizationStatusRequest request, CancellationToken ct = default)
    {
        var org = await db.Organizations.IgnoreQueryFilters([QueryFilters.Tenant]).FirstOrDefaultAsync(o => o.Id == id, ct)
                  ?? throw NotFoundException.For("Organization", id);

        if (org.Status != request.Status)
        {
            org.Status = request.Status;
            audit.Record($"platform.organization_{request.Status.ToString().ToLowerInvariant()}", nameof(Organization),
                org.Id.ToString(), new { request.Reason }, org.Id);
            await db.SaveChangesAsync(ct);

            if (request.Status == OrganizationStatus.Suspended)
            {
                var userIds = await db.Users.IgnoreQueryFilters()
                    .Where(u => u.OrganizationId == id).Select(u => u.Id).ToListAsync(ct);
                foreach (var userId in userIds)
                    await authService.RevokeAllSessionsForUserAsync(userId, "Organization suspended", null, ct);
            }
        }

        return await GetOrganizationAsync(id, ct);
    }

    public async Task<PlatformStatsDto> GetStatsAsync(CancellationToken ct = default)
    {
        var monthStart = new DateTime(clock.GetUtcNow().Year, clock.GetUtcNow().Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var orgs = db.Organizations.IgnoreQueryFilters([QueryFilters.Tenant]);

        return new PlatformStatsDto(
            await orgs.CountAsync(ct),
            await orgs.CountAsync(o => o.Status == OrganizationStatus.Active, ct),
            await db.Users.CountAsync(ct),
            await db.Tickets.IgnoreQueryFilters([QueryFilters.Tenant]).CountAsync(ct),
            await db.Conversations.IgnoreQueryFilters([QueryFilters.Tenant]).CountAsync(ct),
            await db.AIUsageLogs.IgnoreQueryFilters([QueryFilters.Tenant])
                .Where(l => l.CreatedAt >= monthStart).SumAsync(l => (long)l.TotalTokens, ct));
    }

    public async Task<IReadOnlyList<PlanDto>> GetPlansAsync(CancellationToken ct = default) =>
        await db.Plans.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.SortOrder)
            .Select(p => new PlanDto(p.Id, p.Name, p.Tier, p.Description, p.MonthlyPrice, p.Currency, p.MaxAgents,
                p.MaxTicketsPerMonth, p.MaxAiTokensPerMonth, p.MaxDocuments, p.MaxStorageMb))
            .ToListAsync(ct);

    /// <summary>Loads plan and counts for a page of organizations with one query per aggregate.</summary>
    private async Task<IReadOnlyList<PlatformOrganizationDto>> EnrichAsync(IReadOnlyList<Organization> orgs, CancellationToken ct)
    {
        var ids = orgs.Select(o => o.Id).ToList();

        var subscriptions = await db.Subscriptions.AsNoTracking().IgnoreQueryFilters([QueryFilters.Tenant])
            .Where(s => ids.Contains(s.OrganizationId))
            .Select(s => new { s.OrganizationId, PlanName = s.Plan!.Name, s.Status })
            .ToDictionaryAsync(s => s.OrganizationId, ct);

        var userCounts = await db.Users.IgnoreQueryFilters([QueryFilters.Tenant])
            .Where(u => u.OrganizationId != null && ids.Contains(u.OrganizationId.Value))
            .GroupBy(u => u.OrganizationId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var ticketCounts = await db.Tickets.IgnoreQueryFilters([QueryFilters.Tenant])
            .Where(t => ids.Contains(t.OrganizationId))
            .GroupBy(t => t.OrganizationId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        return orgs.Select(o =>
        {
            subscriptions.TryGetValue(o.Id, out var sub);
            return new PlatformOrganizationDto(o.Id, o.Name, o.Slug, o.Status, sub?.PlanName, sub?.Status,
                userCounts.GetValueOrDefault(o.Id), ticketCounts.GetValueOrDefault(o.Id), o.CreatedAt);
        }).ToList();
    }
}
