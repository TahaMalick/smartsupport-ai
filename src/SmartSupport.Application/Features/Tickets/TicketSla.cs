using SmartSupport.Domain.Enums;

namespace SmartSupport.Application.Features.Tickets;

public static class TicketSla
{
    /// <summary>A target is "at risk" when less than this share of its window remains.</summary>
    private static readonly TimeSpan AtRiskThreshold = TimeSpan.FromHours(1);

    /// <summary>
    /// Derives the SLA state from the stored timestamps.
    /// Met/Breached once the ticket is resolved; otherwise Breached when a target has passed,
    /// AtRisk when the next target is less than an hour away, else OnTrack.
    /// </summary>
    public static SlaState Compute(
        TicketStatus status,
        DateTime? firstResponseDueAt,
        DateTime? resolutionDueAt,
        DateTime? firstRespondedAt,
        DateTime? completedAt,
        bool breachedFlag,
        DateTime now)
    {
        if (firstResponseDueAt is null && resolutionDueAt is null) return SlaState.None;

        if (completedAt is { } done || status is TicketStatus.Resolved or TicketStatus.Closed)
        {
            var finished = completedAt ?? now;
            return breachedFlag || (resolutionDueAt is { } due && finished > due) ? SlaState.Breached : SlaState.Met;
        }

        if (breachedFlag) return SlaState.Breached;
        if (firstRespondedAt is null && firstResponseDueAt is { } firstDue && now > firstDue) return SlaState.Breached;
        if (resolutionDueAt is { } resolutionDue && now > resolutionDue) return SlaState.Breached;

        var next = firstRespondedAt is null ? firstResponseDueAt ?? resolutionDueAt : resolutionDueAt;
        return next is { } target && target - now < AtRiskThreshold ? SlaState.AtRisk : SlaState.OnTrack;
    }
}
