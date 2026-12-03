using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartSupport.API.Infrastructure;
using SmartSupport.Application.Common.Files;
using SmartSupport.Application.Features.Tickets;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Controllers;

/// <summary>
/// Tickets. Admins and agents see every ticket of their organization; customers only their own
/// (internal notes are never returned to customers). Create and reply accept multipart/form-data
/// so attachments travel with the message.
/// </summary>
[Route("api/tickets")]
[Authorize(Policy = Policies.TenantMember)]
public sealed class TicketsController(ITicketService tickets) : ApiControllerBase
{
    private const long MaxRequestBytes = FileUploadRules.MaxFileBytes * FileUploadRules.MaxFilesPerMessage + 1_000_000;

    /// <summary>
    /// Filters: view=active, status, priority, categoryId, tagId, mine, unassigned, assignedAgentId, customerId,
    /// slaBreached, includeArchived, search. Sort: updatedAt (default), createdAt, priority, number, due.
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<TicketListItemDto>>>> List([FromQuery] TicketListQuery query, CancellationToken ct) =>
        Success(await tickets.ListAsync(query, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> Get(Guid id, CancellationToken ct) =>
        Success(await tickets.GetAsync(id, ct));

    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> Create([FromForm] CreateTicketForm form, CancellationToken ct)
    {
        var request = new CreateTicketRequest(form.Subject ?? "", form.Description ?? "", form.Priority, form.CategoryId,
            form.CustomerId, form.TagIds);
        await ValidationFilter.ValidateAsync(HttpContext.RequestServices, request, ct);
        return Success(await tickets.CreateAsync(request, ToUploads(form.Files), ct), "Ticket created.");
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> Update(Guid id, UpdateTicketRequest request, CancellationToken ct) =>
        Success(await tickets.UpdateAsync(id, request, ct), "Ticket updated.");

    [HttpPost("{id:guid}/assign")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> Assign(Guid id, AssignTicketRequest request, CancellationToken ct) =>
        Success(await tickets.AssignAsync(id, request, ct), request.AgentId is null ? "Ticket unassigned." : "Ticket assigned.");

    /// <summary>Reply (customers and staff) or internal note (staff only), with optional attachments.</summary>
    [HttpPost("{id:guid}/messages")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> AddMessage(Guid id, [FromForm] TicketMessageForm form, CancellationToken ct)
    {
        var request = new AddTicketMessageRequest(form.Body ?? "", form.IsInternalNote);
        await ValidationFilter.ValidateAsync(HttpContext.RequestServices, request, ct);
        return Success(await tickets.AddMessageAsync(id, request, ToUploads(form.Files), ct),
            form.IsInternalNote ? "Note added." : "Reply sent.");
    }

    [HttpPut("{id:guid}/tags")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> SetTags(Guid id, SetTicketTagsRequest request, CancellationToken ct) =>
        Success(await tickets.SetTagsAsync(id, request, ct), "Tags updated.");

    [HttpPost("{id:guid}/close")]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> Close(Guid id, CancellationToken ct) =>
        Success(await tickets.CloseAsync(id, ct), "Ticket closed.");

    [HttpPost("{id:guid}/archive")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> Archive(Guid id, CancellationToken ct) =>
        Success(await tickets.SetArchivedAsync(id, true, ct), "Ticket archived.");

    [HttpPost("{id:guid}/unarchive")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> Unarchive(Guid id, CancellationToken ct) =>
        Success(await tickets.SetArchivedAsync(id, false, ct), "Ticket restored.");

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse>> Delete(Guid id, CancellationToken ct)
    {
        await tickets.DeleteAsync(id, ct);
        return Success("Ticket deleted.");
    }

    [HttpPost("{id:guid}/feedback")]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> Feedback(Guid id, TicketFeedbackRequest request, CancellationToken ct) =>
        Success(await tickets.SubmitFeedbackAsync(id, request, ct), "Thanks for your feedback.");

    [HttpGet("{id:guid}/history")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TicketHistoryDto>>>> History(Guid id, CancellationToken ct) =>
        Success(await tickets.GetHistoryAsync(id, ct));

    /// <summary>Downloads an attachment (always as a download, never rendered inline).</summary>
    [HttpGet("{id:guid}/attachments/{attachmentId:guid}")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Download(Guid id, Guid attachmentId, CancellationToken ct)
    {
        var file = await tickets.OpenAttachmentAsync(id, attachmentId, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    private static IReadOnlyList<FileUpload> ToUploads(IReadOnlyList<IFormFile>? files) =>
        files?.Select(f => new FileUpload(f.FileName, f.ContentType, f.Length, f.OpenReadStream)).ToList() ?? [];
}

public sealed class CreateTicketForm
{
    public string? Subject { get; set; }
    public string? Description { get; set; }
    public TicketPriority? Priority { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? CustomerId { get; set; }
    public List<Guid>? TagIds { get; set; }
    public List<IFormFile>? Files { get; set; }
}

public sealed class TicketMessageForm
{
    public string? Body { get; set; }
    public bool IsInternalNote { get; set; }
    public List<IFormFile>? Files { get; set; }
}
