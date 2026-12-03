using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Features.Platform;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Billing;

// ------------------------------------------------------------------ payment provider abstraction

public sealed record PaymentResult(bool Succeeded, string? ExternalCustomerId, string? ExternalSubscriptionId, string? ExternalInvoiceId, string? Error);

/// <summary>
/// Payment provider (Stripe, Paddle, ...). Card details are collected by the provider's hosted UI;
/// this application never receives or stores card data, only the provider's reference ids.
/// </summary>
public interface IPaymentProvider
{
    /// <summary>"Mock" while no real provider is configured.</summary>
    string Name { get; }

    Task<PaymentResult> ChangePlanAsync(Guid organizationId, Plan plan, string? existingCustomerId, CancellationToken ct = default);
}

// ------------------------------------------------------------------ contracts

public sealed record UsageMeterDto(string Key, string Label, long Used, long? Limit);

public sealed record SubscriptionDetailDto(
    PlanDto Plan,
    SubscriptionStatus Status,
    DateTime CurrentPeriodStart,
    DateTime CurrentPeriodEnd,
    bool CancelAtPeriodEnd,
    string PaymentProvider,
    IReadOnlyList<UsageMeterDto> Usage);

public sealed record InvoiceDto(
    Guid Id,
    string InvoiceNumber,
    string PlanName,
    decimal Amount,
    string Currency,
    BillingStatus Status,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    DateTime? PaidAt,
    DateTime CreatedAt);

public sealed record ChangePlanRequest(Guid PlanId);

public sealed class ChangePlanRequestValidator : AbstractValidator<ChangePlanRequest>
{
    public ChangePlanRequestValidator() => RuleFor(x => x.PlanId).NotEmpty();
}

public interface IBillingService
{
    Task<SubscriptionDetailDto> GetSubscriptionAsync(CancellationToken ct = default);
    Task<SubscriptionDetailDto> ChangePlanAsync(ChangePlanRequest request, CancellationToken ct = default);
    Task<SubscriptionDetailDto> SetCancelAtPeriodEndAsync(bool cancel, CancellationToken ct = default);
    Task<PagedResult<InvoiceDto>> ListInvoicesAsync(PageQuery query, CancellationToken ct = default);
}

/// <summary>
/// Subscription, usage against plan limits, plan changes and invoices for the caller's organization.
/// Downgrades are refused when current usage would exceed the new plan's limits.
/// </summary>
internal sealed class BillingService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IPaymentProvider payments,
    IAuditService audit,
    TimeProvider clock) : IBillingService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<SubscriptionDetailDto> GetSubscriptionAsync(CancellationToken ct = default)
    {
        var subscription = await LoadSubscriptionAsync(ct);
        var plan = subscription.Plan!;
        var usage = await MeasureUsageAsync(ct);

        return new SubscriptionDetailDto(
            ToDto(plan),
            subscription.Status,
            subscription.CurrentPeriodStart,
            subscription.CurrentPeriodEnd,
            subscription.CancelAtPeriodEnd,
            payments.Name,
            [
                new("agents", "Team seats", usage.Staff, plan.MaxAgents),
                new("tickets", "Tickets this month", usage.TicketsThisMonth, plan.MaxTicketsPerMonth),
                new("aiTokens", "AI tokens this month", usage.AiTokensThisMonth, plan.MaxAiTokensPerMonth),
                new("documents", "Knowledge documents", usage.Documents, plan.MaxDocuments),
                new("storageMb", "Storage (MB)", usage.StorageMb, plan.MaxStorageMb)
            ]);
    }

    public async Task<SubscriptionDetailDto> ChangePlanAsync(ChangePlanRequest request, CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        var subscription = await LoadSubscriptionAsync(ct);
        var plan = await db.Plans.FirstOrDefaultAsync(p => p.Id == request.PlanId && p.IsActive, ct)
                   ?? throw ValidationException.For("planId", "That plan isn't available.");

        if (subscription.PlanId == plan.Id && subscription.Status == SubscriptionStatus.Active && !subscription.CancelAtPeriodEnd)
            return await GetSubscriptionAsync(ct);

        // A plan change must not leave the organization over its new limits.
        var usage = await MeasureUsageAsync(ct);
        var problems = new List<string>();
        if (plan.MaxAgents is { } maxAgents && usage.Staff > maxAgents)
            problems.Add($"you have {usage.Staff} team members and {plan.Name} allows {maxAgents}");
        if (plan.MaxDocuments is { } maxDocs && usage.Documents > maxDocs)
            problems.Add($"you have {usage.Documents} knowledge documents and {plan.Name} allows {maxDocs}");
        if (plan.MaxStorageMb is { } maxStorage && usage.StorageMb > maxStorage)
            problems.Add($"you use {usage.StorageMb} MB of storage and {plan.Name} allows {maxStorage} MB");
        if (problems.Count > 0)
            throw new BadRequestException($"You can't switch to {plan.Name} yet: {string.Join("; ", problems)}.");

        var payment = await payments.ChangePlanAsync(orgId, plan, subscription.ExternalCustomerId, ct);
        if (!payment.Succeeded)
            throw new BadRequestException(payment.Error ?? "The payment provider declined the change.");

        var now = Now;
        var previousPlan = subscription.Plan!.Name;
        subscription.PlanId = plan.Id;
        subscription.Status = SubscriptionStatus.Active;
        subscription.CurrentPeriodStart = now;
        subscription.CurrentPeriodEnd = now.AddMonths(1);
        subscription.CancelAtPeriodEnd = false;
        subscription.ExternalCustomerId = payment.ExternalCustomerId ?? subscription.ExternalCustomerId;
        subscription.ExternalSubscriptionId = payment.ExternalSubscriptionId ?? subscription.ExternalSubscriptionId;

        if (plan.MonthlyPrice > 0)
        {
            db.BillingRecords.Add(new BillingRecord
            {
                OrganizationId = orgId,
                SubscriptionId = subscription.Id,
                PlanId = plan.Id,
                InvoiceNumber = $"INV-{now:yyyyMM}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}",
                Amount = plan.MonthlyPrice,
                Currency = plan.Currency,
                Status = BillingStatus.Paid,
                PeriodStart = now,
                PeriodEnd = now.AddMonths(1),
                PaidAt = now,
                ExternalInvoiceId = payment.ExternalInvoiceId
            });
        }

        audit.Record("billing.plan_changed", nameof(Subscription), subscription.Id.ToString(),
            new { from = previousPlan, to = plan.Name, provider = payments.Name });
        await db.SaveChangesAsync(ct);
        return await GetSubscriptionAsync(ct);
    }

    public async Task<SubscriptionDetailDto> SetCancelAtPeriodEndAsync(bool cancel, CancellationToken ct = default)
    {
        var subscription = await LoadSubscriptionAsync(ct);
        if (subscription.Plan!.Tier == PlanTier.Free && cancel)
            throw new BadRequestException("The Free plan has nothing to cancel.");

        if (subscription.CancelAtPeriodEnd != cancel)
        {
            subscription.CancelAtPeriodEnd = cancel;
            audit.Record(cancel ? "billing.cancel_scheduled" : "billing.cancel_reverted", nameof(Subscription), subscription.Id.ToString());
            await db.SaveChangesAsync(ct);
        }
        return await GetSubscriptionAsync(ct);
    }

    public async Task<PagedResult<InvoiceDto>> ListInvoicesAsync(PageQuery query, CancellationToken ct = default) =>
        await db.BillingRecords.AsNoTracking()
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new InvoiceDto(
                b.Id, b.InvoiceNumber,
                db.Plans.Where(p => p.Id == b.PlanId).Select(p => p.Name).FirstOrDefault() ?? "",
                b.Amount, b.Currency, b.Status, b.PeriodStart, b.PeriodEnd, b.PaidAt, b.CreatedAt))
            .ToPagedResultAsync(query, ct);

    // ------------------------------------------------------------------ helpers

    private async Task<Subscription> LoadSubscriptionAsync(CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        return await db.Subscriptions.Include(s => s.Plan).FirstOrDefaultAsync(s => s.OrganizationId == orgId, ct)
               ?? throw new NotFoundException("No subscription found for this organization.");
    }

    private sealed record Usage(int Staff, int TicketsThisMonth, long AiTokensThisMonth, int Documents, long StorageMb);

    private async Task<Usage> MeasureUsageAsync(CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        var now = Now;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        var staff = await db.Users.CountAsync(u => u.OrganizationId == orgId && u.IsActive &&
            db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && Roles.Staff.Contains(r.Name!))), ct);
        var tickets = await db.Tickets.IgnoreQueryFilters([QueryFilters.SoftDelete]).CountAsync(t => t.CreatedAt >= monthStart, ct);
        var tokens = await db.AIUsageLogs.Where(l => l.CreatedAt >= monthStart).SumAsync(l => (long)l.TotalTokens, ct);
        var documents = await db.KnowledgeDocuments.CountAsync(ct);
        var bytes = await db.TicketAttachments.SumAsync(a => (long?)a.SizeBytes, ct) ?? 0;
        bytes += await db.KnowledgeDocuments.SumAsync(d => (long?)d.SizeBytes, ct) ?? 0;

        return new Usage(staff, tickets, tokens, documents, (long)Math.Ceiling(bytes / 1024d / 1024d));
    }

    private static PlanDto ToDto(Plan p) => new(p.Id, p.Name, p.Tier, p.Description, p.MonthlyPrice, p.Currency, p.MaxAgents,
        p.MaxTicketsPerMonth, p.MaxAiTokensPerMonth, p.MaxDocuments, p.MaxStorageMb);
}
