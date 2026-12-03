using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common.Ai;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Application.Features.Assistant;

public sealed record AiUsageByOperationDto(AiOperation Operation, int Calls, long Tokens, decimal EstimatedCostUsd);

public sealed record AiUsageDayDto(DateOnly Date, long Tokens, int Calls);

public sealed record AiUsageSummaryDto(
    DateOnly PeriodStart,
    DateOnly PeriodEnd,
    long TokensUsed,
    long? TokenLimit,
    double? PercentUsed,
    decimal EstimatedCostUsd,
    int FailedCalls,
    IReadOnlyList<AiUsageByOperationDto> ByOperation,
    IReadOnlyList<AiUsageDayDto> Daily,
    int BotConversations,
    int ResolvedByAi,
    int HandedOff,
    double? HandoffRate,
    int HelpfulAnswers,
    int UnhelpfulAnswers,
    int IndexedDocuments,
    int KnowledgeChunks,
    string Provider,
    bool IsDevelopmentMock);

public interface IAiUsageService
{
    /// <summary>Throws <see cref="AiQuotaExceededException"/> when the organization's monthly token allowance is used up.</summary>
    Task EnsureWithinQuotaAsync(Guid organizationId, CancellationToken ct = default);

    /// <summary>Adds a usage row and saves it.</summary>
    Task RecordAsync(Guid organizationId, Guid? userId, Guid? conversationId, AiOperation operation, string model,
        int promptTokens, int completionTokens, int latencyMs, bool succeeded, CancellationToken ct = default);

    Task<AiUsageSummaryDto> GetSummaryAsync(CancellationToken ct = default);
}

internal sealed class AiUsageService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IAiClient ai,
    TimeProvider clock) : IAiUsageService
{
    /// <summary>
    /// List prices (USD per 1M tokens, input/output) used for cost estimates only. Unknown models are
    /// estimated at the gpt-4o-mini rate; the development mock costs nothing.
    /// </summary>
    private static readonly Dictionary<string, (decimal Input, decimal Output)> Prices = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gpt-4o-mini"] = (0.15m, 0.60m),
        ["gpt-4.1-mini"] = (0.40m, 1.60m),
        ["gpt-4.1-nano"] = (0.10m, 0.40m),
        ["gpt-4o"] = (2.50m, 10.00m),
        ["text-embedding-3-small"] = (0.02m, 0m),
        ["text-embedding-3-large"] = (0.13m, 0m)
    };

    public async Task EnsureWithinQuotaAsync(Guid organizationId, CancellationToken ct = default)
    {
        var limit = await db.Subscriptions.AsNoTracking()
            .Where(s => s.OrganizationId == organizationId)
            .Select(s => s.Plan!.MaxAiTokensPerMonth)
            .FirstOrDefaultAsync(ct);
        if (limit is null) return;

        var (start, _) = CurrentPeriod();
        var used = await db.AIUsageLogs.AsNoTracking()
            .Where(l => l.OrganizationId == organizationId && l.CreatedAt >= start)
            .SumAsync(l => (long)l.TotalTokens, ct);

        if (used >= limit)
            throw new AiQuotaExceededException(
                "Your organization has used this month's AI allowance. Upgrade your plan or wait for the next billing month.");
    }

    public async Task RecordAsync(Guid organizationId, Guid? userId, Guid? conversationId, AiOperation operation, string model,
        int promptTokens, int completionTokens, int latencyMs, bool succeeded, CancellationToken ct = default)
    {
        db.AIUsageLogs.Add(new AIUsageLog
        {
            OrganizationId = organizationId,
            UserId = userId,
            ConversationId = conversationId,
            Operation = operation,
            Model = model.Length > 64 ? model[..64] : model,
            PromptTokens = promptTokens,
            CompletionTokens = completionTokens,
            TotalTokens = promptTokens + completionTokens,
            EstimatedCostUsd = ai.IsDevelopmentMock ? 0m : EstimateCost(model, promptTokens, completionTokens),
            LatencyMs = latencyMs,
            Succeeded = succeeded
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<AiUsageSummaryDto> GetSummaryAsync(CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        var (start, end) = CurrentPeriod();

        var logs = await db.AIUsageLogs.AsNoTracking()
            .Where(l => l.OrganizationId == orgId && l.CreatedAt >= start && l.CreatedAt < end)
            .Select(l => new { l.Operation, l.TotalTokens, l.EstimatedCostUsd, l.Succeeded, l.CreatedAt })
            .ToListAsync(ct);

        var limit = await db.Subscriptions.AsNoTracking()
            .Where(s => s.OrganizationId == orgId)
            .Select(s => s.Plan!.MaxAiTokensPerMonth)
            .FirstOrDefaultAsync(ct);

        var used = logs.Sum(l => (long)l.TotalTokens);
        var byOperation = logs.GroupBy(l => l.Operation)
            .Select(g => new AiUsageByOperationDto(g.Key, g.Count(), g.Sum(l => (long)l.TotalTokens), g.Sum(l => l.EstimatedCostUsd)))
            .OrderByDescending(x => x.Tokens)
            .ToList();

        var daily = new List<AiUsageDayDto>();
        for (var day = DateOnly.FromDateTime(start); day < DateOnly.FromDateTime(end) && day <= DateOnly.FromDateTime(Now); day = day.AddDays(1))
        {
            var dayLogs = logs.Where(l => DateOnly.FromDateTime(l.CreatedAt) == day).ToList();
            daily.Add(new AiUsageDayDto(day, dayLogs.Sum(l => (long)l.TotalTokens), dayLogs.Count));
        }

        var conversations = db.Conversations.AsNoTracking().Where(c => c.OrganizationId == orgId && c.CreatedAt >= start && c.CreatedAt < end);
        var botConversations = await conversations.CountAsync(c => c.Messages.Any(m => m.Role == ChatMessageRole.Assistant), ct);
        var resolvedByAi = await conversations.CountAsync(c => c.ResolvedByAi, ct);
        var handedOff = await conversations.CountAsync(c => c.HandedOffAt != null, ct);

        var feedback = await db.ChatMessages.AsNoTracking()
            .Where(m => m.OrganizationId == orgId && m.Role == ChatMessageRole.Assistant && m.Feedback != null && m.CreatedAt >= start)
            .GroupBy(m => m.Feedback)
            .Select(g => new { Value = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var indexedDocuments = await db.KnowledgeDocuments.AsNoTracking().CountAsync(d => d.Status == DocumentStatus.Indexed, ct);
        var chunks = await db.DocumentChunks.AsNoTracking().CountAsync(ct);

        return new AiUsageSummaryDto(
            DateOnly.FromDateTime(start),
            DateOnly.FromDateTime(end.AddDays(-1)),
            used,
            limit,
            limit is > 0 ? Math.Round(100d * used / limit.Value, 1) : null,
            logs.Sum(l => l.EstimatedCostUsd),
            logs.Count(l => !l.Succeeded),
            byOperation,
            daily,
            botConversations,
            resolvedByAi,
            handedOff,
            botConversations == 0 ? null : Math.Round(100d * handedOff / botConversations, 1),
            feedback.Where(f => f.Value > 0).Sum(f => f.Count),
            feedback.Where(f => f.Value < 0).Sum(f => f.Count),
            indexedDocuments,
            chunks,
            ai.ProviderName,
            ai.IsDevelopmentMock);
    }

    internal static decimal EstimateCost(string model, int promptTokens, int completionTokens)
    {
        var key = Prices.Keys.FirstOrDefault(k => model.StartsWith(k, StringComparison.OrdinalIgnoreCase)) ?? "gpt-4o-mini";
        var (input, output) = Prices[key];
        return Math.Round((promptTokens * input + completionTokens * output) / 1_000_000m, 6);
    }

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    private (DateTime Start, DateTime End) CurrentPeriod()
    {
        var now = Now;
        var start = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return (start, start.AddMonths(1));
    }
}
