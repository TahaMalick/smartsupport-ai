using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartSupport.Application.Features.Analytics;
using SmartSupport.Application.Features.Billing;
using SmartSupport.Application.Features.Notifications;
using SmartSupport.Application.Features.Taxonomy;
using SmartSupport.Application.Features.Team;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Controllers;

/// <summary>Ticket categories, tags and SLA targets of the caller's organization.</summary>
[Route("api/organization")]
[Authorize(Policy = Policies.TenantMember)]
public sealed class TaxonomyController(ITaxonomyService taxonomy) : ApiControllerBase
{
    /// <summary>Categories are readable by everyone in the organization (customers pick one when opening a request).</summary>
    [HttpGet("categories")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<CategoryDto>>>> Categories(CancellationToken ct) =>
        Success(await taxonomy.ListCategoriesAsync(ct));

    [HttpPost("categories")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<CategoryDto>>> CreateCategory(UpsertCategoryRequest request, CancellationToken ct) =>
        Success(await taxonomy.CreateCategoryAsync(request, ct), "Category created.");

    [HttpPut("categories/{id:guid}")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<CategoryDto>>> UpdateCategory(Guid id, UpsertCategoryRequest request, CancellationToken ct) =>
        Success(await taxonomy.UpdateCategoryAsync(id, request, ct), "Category saved.");

    [HttpDelete("categories/{id:guid}")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse>> DeleteCategory(Guid id, CancellationToken ct)
    {
        await taxonomy.DeleteCategoryAsync(id, ct);
        return Success("Category deleted.");
    }

    [HttpGet("tags")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TagAdminDto>>>> Tags(CancellationToken ct) =>
        Success(await taxonomy.ListTagsAsync(ct));

    [HttpPost("tags")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<TagAdminDto>>> CreateTag(UpsertTagRequest request, CancellationToken ct) =>
        Success(await taxonomy.CreateTagAsync(request, ct), "Tag created.");

    [HttpPut("tags/{id:guid}")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<TagAdminDto>>> UpdateTag(Guid id, UpsertTagRequest request, CancellationToken ct) =>
        Success(await taxonomy.UpdateTagAsync(id, request, ct), "Tag saved.");

    [HttpDelete("tags/{id:guid}")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse>> DeleteTag(Guid id, CancellationToken ct)
    {
        await taxonomy.DeleteTagAsync(id, ct);
        return Success("Tag deleted.");
    }

    [HttpGet("sla-policies")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SlaPolicyDto>>>> SlaPolicies(CancellationToken ct) =>
        Success(await taxonomy.ListSlaPoliciesAsync(ct));

    /// <summary>Changes apply to new tickets and to open clocks when a ticket's priority changes.</summary>
    [HttpPut("sla-policies")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SlaPolicyDto>>>> UpdateSlaPolicies(UpdateSlaPoliciesRequest request, CancellationToken ct) =>
        Success(await taxonomy.UpdateSlaPoliciesAsync(request, ct), "SLA targets saved.");
}

/// <summary>Directory lookups for staff: assignable agents and customers.</summary>
[Route("api/team")]
[Authorize(Policy = Policies.Staff)]
public sealed class TeamDirectoryController(ITeamDirectoryService directory) : ApiControllerBase
{
    [HttpGet("agents")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AgentDto>>>> Agents(CancellationToken ct) =>
        Success(await directory.ListAgentsAsync(ct));

    [HttpGet("customers")]
    public async Task<ActionResult<ApiResponse<PagedResult<CustomerSummaryDto>>>> Customers([FromQuery] PageQuery query, CancellationToken ct) =>
        Success(await directory.ListCustomersAsync(query, ct));

    [HttpPut("availability/me")]
    public async Task<ActionResult<ApiResponse<AgentDto>>> SetMyAvailability(SetAvailabilityRequest request, CancellationToken ct) =>
        Success(await directory.SetMyAvailabilityAsync(request, ct), "Status updated.");
}

/// <summary>The signed-in user's in-app notifications.</summary>
[Route("api/notifications")]
[Authorize]
public sealed class NotificationsController(INotificationService notifications) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<NotificationDto>>>> List([FromQuery] NotificationListQuery query, CancellationToken ct) =>
        Success(await notifications.ListAsync(query, ct));

    [HttpGet("unread-count")]
    public async Task<ActionResult<ApiResponse<int>>> UnreadCount(CancellationToken ct) =>
        Success(await notifications.UnreadCountAsync(ct));

    [HttpPost("{id:guid}/read")]
    public async Task<ActionResult<ApiResponse>> MarkRead(Guid id, CancellationToken ct)
    {
        await notifications.MarkReadAsync(id, ct);
        return Success("Marked as read.");
    }

    [HttpPost("read-all")]
    public async Task<ActionResult<ApiResponse>> MarkAllRead(CancellationToken ct)
    {
        await notifications.MarkAllReadAsync(ct);
        return Success("All notifications marked as read.");
    }
}

/// <summary>Live dashboard analytics computed from the organization's tickets, feedback and conversations.</summary>
[Route("api/analytics")]
[Authorize(Policy = Policies.Staff)]
public sealed class AnalyticsController(IAnalyticsService analytics) : ApiControllerBase
{
    /// <summary><paramref name="days"/>: length of the volume chart (7-90, default 14).</summary>
    [HttpGet("dashboard")]
    public async Task<ActionResult<ApiResponse<DashboardAnalyticsDto>>> Dashboard([FromQuery] int days = 14, CancellationToken ct = default) =>
        Success(await analytics.GetDashboardAsync(days, ct));

    /// <summary>Per-agent performance over the last <paramref name="days"/> days (7-90, default 30).</summary>
    [HttpGet("team")]
    public async Task<ActionResult<ApiResponse<TeamPerformanceDto>>> Team([FromQuery] int days = 30, CancellationToken ct = default) =>
        Success(await analytics.GetTeamPerformanceAsync(days, ct));
}

/// <summary>Subscription, usage, plan changes and invoices. Business Admin only.</summary>
[Route("api/billing")]
[Authorize(Policy = Policies.BusinessAdmin)]
public sealed class BillingController(IBillingService billing) : ApiControllerBase
{
    [HttpGet("subscription")]
    public async Task<ActionResult<ApiResponse<SubscriptionDetailDto>>> Subscription(CancellationToken ct) =>
        Success(await billing.GetSubscriptionAsync(ct));

    /// <summary>Switches plan through the configured payment provider (a development mock by default).</summary>
    [HttpPost("change-plan")]
    public async Task<ActionResult<ApiResponse<SubscriptionDetailDto>>> ChangePlan(ChangePlanRequest request, CancellationToken ct) =>
        Success(await billing.ChangePlanAsync(request, ct), "Plan updated.");

    [HttpPost("cancel")]
    public async Task<ActionResult<ApiResponse<SubscriptionDetailDto>>> Cancel(CancellationToken ct) =>
        Success(await billing.SetCancelAtPeriodEndAsync(true, ct), "Your subscription will end at the close of this billing period.");

    [HttpPost("resume")]
    public async Task<ActionResult<ApiResponse<SubscriptionDetailDto>>> Resume(CancellationToken ct) =>
        Success(await billing.SetCancelAtPeriodEndAsync(false, ct), "Your subscription will renew as usual.");

    [HttpGet("invoices")]
    public async Task<ActionResult<ApiResponse<PagedResult<InvoiceDto>>>> Invoices([FromQuery] PageQuery query, CancellationToken ct) =>
        Success(await billing.ListInvoicesAsync(query, ct));
}
