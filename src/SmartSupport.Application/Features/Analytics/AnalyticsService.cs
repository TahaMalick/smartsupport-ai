using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Application.Features.Analytics;

public sealed record StatusCountDto(TicketStatus Status, int Count);

public sealed record VolumePointDto(DateOnly Date, int Created, int Resolved);

public sealed record AgentPerformanceDto(
    Guid AgentId,
    string Name,
    string? AvatarUrl,
    int ActiveTickets,
    int ResolvedLast30Days,
    double? AvgFirstResponseMinutes,
    double? AvgResolutionMinutes);

/// <summary>Dashboard figures. Every value is computed from the organization's real data.</summary>
public sealed record DashboardAnalyticsDto(
    int TotalTickets,
    int OpenTickets,
    int PendingTickets,
    int ResolvedTickets,
    IReadOnlyList<StatusCountDto> StatusDistribution,
    double? AvgFirstResponseMinutes,
    double? AvgResolutionMinutes,
    double? CsatAverage,
    int CsatResponses,
    double? SlaCompliancePercent,
    double? AiResolutionRatePercent,
    int ConversationsLast30Days,
    IReadOnlyList<VolumePointDto> Volume,
    IReadOnlyList<AgentPerformanceDto> AgentPerformance);

public sealed record AgentStatsDto(
    Guid AgentId,
    string Name,
    string? AvatarUrl,
    string Role,
    AgentStatus Status,
    int ActiveTickets,
    int AssignedInPeriod,
    int ResolvedInPeriod,
    double? AvgFirstResponseMinutes,
    double? AvgResolutionMinutes,
    double? SlaCompliancePercent,
    double? CsatAverage,
    int CsatResponses,
    int ChatsHandled);

public sealed record TeamPerformanceDto(int Days, IReadOnlyList<AgentStatsDto> Agents);

public interface IAnalyticsService
{
    Task<DashboardAnalyticsDto> GetDashboardAsync(int days = 14, CancellationToken ct = default);

    /// <summary>Per-agent figures over the last <paramref name="days"/> (7-90).</summary>
    Task<TeamPerformanceDto> GetTeamPerformanceAsync(int days = 30, CancellationToken ct = default);
}

/// <summary>
/// Aggregates are computed over the last 30 days (volume chart: <c>days</c>, max 90).
/// Status totals and counts run in SQL; timing averages are computed in memory over the
/// bounded 30-day window, which keeps the queries portable across SQL Server and SQLite.
/// </summary>
internal sealed class AnalyticsService(IApplicationDbContext db, ICurrentUser currentUser, TimeProvider clock) : IAnalyticsService
{
    private static readonly IReadOnlyList<TicketStatus> Active = [TicketStatus.Open, TicketStatus.InProgress, TicketStatus.Pending];

    public async Task<DashboardAnalyticsDto> GetDashboardAsync(int days = 14, CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        days = Math.Clamp(days, 7, 90);
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now);
        var windowStart = now.AddDays(-30);
        var volumeStart = today.AddDays(-(days - 1)).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var since = windowStart < volumeStart ? windowStart : volumeStart;

        var statusCounts = await db.Tickets.AsNoTracking()
            .GroupBy(t => t.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        int CountOf(TicketStatus s) => statusCounts.FirstOrDefault(x => x.Status == s)?.Count ?? 0;

        var recent = await db.Tickets.AsNoTracking()
            .Where(t => t.CreatedAt >= since || (t.ResolvedAt != null && t.ResolvedAt >= since))
            .Select(t => new
            {
                t.CreatedAt, t.FirstRespondedAt, t.ResolvedAt, t.ResolutionDueAt, t.SlaBreached, t.AssignedAgentId
            })
            .ToListAsync(ct);

        var firstResponses = recent.Where(t => t.CreatedAt >= windowStart && t.FirstRespondedAt != null)
            .Select(t => (t.FirstRespondedAt!.Value - t.CreatedAt).TotalMinutes).ToList();
        var resolved30 = recent.Where(t => t.ResolvedAt != null && t.ResolvedAt >= windowStart).ToList();
        var resolutionTimes = resolved30.Select(t => (t.ResolvedAt!.Value - t.CreatedAt).TotalMinutes).ToList();
        var slaMet = resolved30.Count(t => !t.SlaBreached && (t.ResolutionDueAt == null || t.ResolvedAt <= t.ResolutionDueAt));

        var csat = await db.CustomerFeedback.AsNoTracking()
            .Where(f => f.CreatedAt >= windowStart)
            .Select(f => f.Rating)
            .ToListAsync(ct);

        var conversations = await db.Conversations.AsNoTracking()
            .Where(c => c.CreatedAt >= windowStart)
            .Select(c => new { c.ResolvedByAi, c.Status })
            .ToListAsync(ct);
        var finishedConversations = conversations.Where(c => c.Status == ConversationStatus.Closed).ToList();

        var volume = Enumerable.Range(0, days)
            .Select(i => today.AddDays(-(days - 1) + i))
            .Select(d => new VolumePointDto(
                d,
                recent.Count(t => DateOnly.FromDateTime(t.CreatedAt) == d),
                recent.Count(t => t.ResolvedAt is { } r && DateOnly.FromDateTime(r) == d)))
            .ToList();

        var agents = await (
                from u in db.Users
                where u.OrganizationId == orgId && u.IsActive
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where r.Name == Roles.SupportAgent || r.Name == Roles.BusinessAdmin
                select new
                {
                    u.Id,
                    Name = u.FirstName + " " + u.LastName,
                    u.AvatarUrl,
                    ActiveCount = db.Tickets.Count(t => t.AssignedAgentId == u.Id && Active.Contains(t.Status))
                })
            .ToListAsync(ct);

        var performance = agents
            .Select(a =>
            {
                var mine = recent.Where(t => t.AssignedAgentId == a.Id).ToList();
                var mineResolved = mine.Where(t => t.ResolvedAt != null && t.ResolvedAt >= windowStart).ToList();
                var mineFirst = mine.Where(t => t.CreatedAt >= windowStart && t.FirstRespondedAt != null)
                    .Select(t => (t.FirstRespondedAt!.Value - t.CreatedAt).TotalMinutes).ToList();
                return new AgentPerformanceDto(a.Id, a.Name, a.AvatarUrl, a.ActiveCount, mineResolved.Count,
                    Average(mineFirst),
                    Average(mineResolved.Select(t => (t.ResolvedAt!.Value - t.CreatedAt).TotalMinutes).ToList()));
            })
            .Where(p => p.ActiveTickets > 0 || p.ResolvedLast30Days > 0)
            .OrderByDescending(p => p.ResolvedLast30Days)
            .ThenByDescending(p => p.ActiveTickets)
            .ToList();

        return new DashboardAnalyticsDto(
            statusCounts.Sum(s => s.Count),
            CountOf(TicketStatus.Open) + CountOf(TicketStatus.InProgress),
            CountOf(TicketStatus.Pending),
            CountOf(TicketStatus.Resolved) + CountOf(TicketStatus.Closed),
            Enum.GetValues<TicketStatus>().Select(s => new StatusCountDto(s, CountOf(s))).ToList(),
            Average(firstResponses),
            Average(resolutionTimes),
            csat.Count == 0 ? null : Math.Round(csat.Average(), 2),
            csat.Count,
            resolved30.Count == 0 ? null : Math.Round(100.0 * slaMet / resolved30.Count, 1),
            finishedConversations.Count == 0 ? null : Math.Round(100.0 * finishedConversations.Count(c => c.ResolvedByAi) / finishedConversations.Count, 1),
            conversations.Count,
            volume,
            performance);
    }

    public async Task<TeamPerformanceDto> GetTeamPerformanceAsync(int days = 30, CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        days = Math.Clamp(days, 7, 90);
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-days);

        var staff = await (
                from u in db.Users
                where u.OrganizationId == orgId && u.IsActive
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where r.Name == Roles.SupportAgent || r.Name == Roles.BusinessAdmin
                select new
                {
                    u.Id,
                    Name = u.FirstName + " " + u.LastName,
                    u.AvatarUrl,
                    Role = r.Name!,
                    Status = db.AgentAvailability.Where(a => a.UserId == u.Id).Select(a => (AgentStatus?)a.Status).FirstOrDefault(),
                    ActiveCount = db.Tickets.Count(t => t.AssignedAgentId == u.Id && Active.Contains(t.Status))
                })
            .ToListAsync(ct);

        var tickets = await db.Tickets.AsNoTracking()
            .Where(t => t.AssignedAgentId != null && (t.CreatedAt >= since || (t.ResolvedAt != null && t.ResolvedAt >= since)))
            .Select(t => new { t.AssignedAgentId, t.CreatedAt, t.FirstRespondedAt, t.ResolvedAt, t.ResolutionDueAt, t.SlaBreached })
            .ToListAsync(ct);

        var ratings = await db.CustomerFeedback.AsNoTracking()
            .Where(f => f.CreatedAt >= since && f.TicketId != null)
            .Select(f => new { f.Rating, Agent = db.Tickets.Where(t => t.Id == f.TicketId).Select(t => t.AssignedAgentId).FirstOrDefault() })
            .ToListAsync(ct);

        var chats = await db.Conversations.AsNoTracking()
            .Where(c => c.AssignedAgentId != null && c.CreatedAt >= since)
            .GroupBy(c => c.AssignedAgentId)
            .Select(g => new { AgentId = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var agents = staff.Select(a =>
            {
                var mine = tickets.Where(t => t.AssignedAgentId == a.Id).ToList();
                var resolved = mine.Where(t => t.ResolvedAt != null && t.ResolvedAt >= since).ToList();
                var firstResponses = mine.Where(t => t.CreatedAt >= since && t.FirstRespondedAt != null)
                    .Select(t => (t.FirstRespondedAt!.Value - t.CreatedAt).TotalMinutes).ToList();
                var slaMet = resolved.Count(t => !t.SlaBreached && (t.ResolutionDueAt == null || t.ResolvedAt <= t.ResolutionDueAt));
                var myRatings = ratings.Where(r => r.Agent == a.Id).Select(r => r.Rating).ToList();

                return new AgentStatsDto(
                    a.Id, a.Name, a.AvatarUrl, a.Role, a.Status ?? AgentStatus.Offline, a.ActiveCount,
                    mine.Count(t => t.CreatedAt >= since),
                    resolved.Count,
                    Average(firstResponses),
                    Average(resolved.Select(t => (t.ResolvedAt!.Value - t.CreatedAt).TotalMinutes).ToList()),
                    resolved.Count == 0 ? null : Math.Round(100.0 * slaMet / resolved.Count, 1),
                    myRatings.Count == 0 ? null : Math.Round(myRatings.Average(), 2),
                    myRatings.Count,
                    chats.FirstOrDefault(c => c.AgentId == a.Id)?.Count ?? 0);
            })
            .OrderByDescending(a => a.ResolvedInPeriod)
            .ThenBy(a => a.Name)
            .ToList();

        return new TeamPerformanceDto(days, agents);
    }

    private static double? Average(IReadOnlyCollection<double> values) =>
        values.Count == 0 ? null : Math.Round(values.Average(), 1);
}
