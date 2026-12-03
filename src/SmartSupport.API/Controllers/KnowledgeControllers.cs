using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using SmartSupport.API.Infrastructure;
using SmartSupport.Application.Common.Files;
using SmartSupport.Application.Features.Assistant;
using SmartSupport.Application.Features.Knowledge;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Controllers;

/// <summary>
/// Knowledge base. Admins and agents can browse every document (including Internal ones); only admins can
/// upload, write articles, edit, re-index and delete. Uploads are indexed in the background.
/// </summary>
[Route("api/knowledge")]
[Authorize(Policy = Policies.Staff)]
public sealed class KnowledgeController(IKnowledgeService knowledge) : ApiControllerBase
{
    private const long MaxRequestBytes = FileUploadRules.MaxFileBytes + 1_000_000;

    /// <summary>Filters: status, visibility, categoryId, search. Sort: createdAt (default), title, size.</summary>
    [HttpGet("documents")]
    public async Task<ActionResult<ApiResponse<PagedResult<KnowledgeDocumentDto>>>> List([FromQuery] KnowledgeListQuery query, CancellationToken ct) =>
        Success(await knowledge.ListAsync(query, ct));

    [HttpGet("stats")]
    public async Task<ActionResult<ApiResponse<KnowledgeStatsDto>>> Stats(CancellationToken ct) =>
        Success(await knowledge.GetStatsAsync(ct));

    /// <summary>Document with its first 50 chunks, so admins can check what the assistant will read.</summary>
    [HttpGet("documents/{id:guid}")]
    public async Task<ActionResult<ApiResponse<KnowledgeDocumentDetailDto>>> Get(Guid id, CancellationToken ct) =>
        Success(await knowledge.GetAsync(id, ct));

    [HttpGet("documents/{id:guid}/file")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var file = await knowledge.DownloadAsync(id, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>Upload a PDF, DOCX, TXT or Markdown file (max 10 MB). Duplicate files are rejected.</summary>
    [HttpPost("documents")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<ActionResult<ApiResponse<KnowledgeDocumentDto>>> Upload([FromForm] UploadDocumentForm form, CancellationToken ct)
    {
        if (form.File is null || form.File.Length == 0)
            throw SmartSupport.Application.Common.Exceptions.ValidationException.For("file", "Choose a file to upload.");
        var request = new UploadDocumentRequest(form.Title, form.Visibility, form.CategoryId);
        await ValidationFilter.ValidateAsync(HttpContext.RequestServices, request, ct);
        var upload = new FileUpload(form.File.FileName, form.File.ContentType, form.File.Length, form.File.OpenReadStream);
        return Success(await knowledge.UploadAsync(request, upload, ct), "Document uploaded. Indexing has started.");
    }

    /// <summary>Write an article (Markdown) directly in the app.</summary>
    [HttpPost("articles")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<KnowledgeDocumentDto>>> CreateArticle(CreateArticleRequest request, CancellationToken ct) =>
        Success(await knowledge.CreateArticleAsync(request, ct), "Article saved. Indexing has started.");

    [HttpPut("documents/{id:guid}")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<KnowledgeDocumentDto>>> Update(Guid id, UpdateDocumentRequest request, CancellationToken ct) =>
        Success(await knowledge.UpdateAsync(id, request, ct), "Document updated.");

    [HttpPost("documents/{id:guid}/reindex")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<KnowledgeDocumentDto>>> Reindex(Guid id, CancellationToken ct) =>
        Success(await knowledge.ReindexAsync(id, ct), "Re-indexing has started.");

    [HttpDelete("documents/{id:guid}")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse>> Delete(Guid id, CancellationToken ct)
    {
        await knowledge.DeleteAsync(id, ct);
        return Success("Document deleted.");
    }

    [HttpGet("categories")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DocumentCategoryDto>>>> Categories(CancellationToken ct) =>
        Success(await knowledge.ListCategoriesAsync(ct));

    [HttpPost("categories")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<DocumentCategoryDto>>> CreateCategory(CreateDocumentCategoryRequest request, CancellationToken ct) =>
        Success(await knowledge.CreateCategoryAsync(request, ct), "Category created.");

    [HttpDelete("categories/{id:guid}")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse>> DeleteCategory(Guid id, CancellationToken ct)
    {
        await knowledge.DeleteCategoryAsync(id, ct);
        return Success("Category deleted. Its documents are now uncategorised.");
    }
}

public sealed class UploadDocumentForm
{
    public IFormFile? File { get; set; }
    public string? Title { get; set; }
    public DocumentVisibility Visibility { get; set; } = DocumentVisibility.Public;
    public Guid? CategoryId { get; set; }
}

/// <summary>Help center for every member of the organization: indexed public articles only.</summary>
[Route("api/help-center")]
[Authorize(Policy = Policies.TenantMember)]
public sealed class HelpCenterController(IKnowledgeService knowledge) : ApiControllerBase
{
    [HttpGet("articles")]
    public async Task<ActionResult<ApiResponse<PagedResult<HelpArticleSummaryDto>>>> Articles([FromQuery] KnowledgeListQuery query, CancellationToken ct) =>
        Success(await knowledge.ListHelpArticlesAsync(query, ct));

    [HttpGet("articles/{id:guid}")]
    public async Task<ActionResult<ApiResponse<HelpArticleDto>>> Article(Guid id, CancellationToken ct) =>
        Success(await knowledge.GetHelpArticleAsync(id, ct));

    [HttpGet("categories")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<DocumentCategoryDto>>>> Categories(CancellationToken ct) =>
        Success(await knowledge.ListCategoriesAsync(ct));
}

/// <summary>
/// AI assistant. Answers are grounded on the organization's knowledge base with numbered citations; customers
/// only get answers from public documents. Every call counts against the plan's monthly token allowance.
/// </summary>
[Route("api/ai")]
[Authorize(Policy = Policies.TenantMember)]
public sealed class AiController(IAssistantService assistant, IAiUsageService usage) : ApiControllerBase
{
    /// <summary>Provider and model in use; the UI labels answers from the development mock.</summary>
    [HttpGet("status")]
    public async Task<ActionResult<ApiResponse<AiStatusDto>>> Status(CancellationToken ct) =>
        Success(await assistant.GetStatusAsync(ct));

    [HttpPost("ask")]
    [EnableRateLimiting(RateLimitPolicies.Ai)]
    public async Task<ActionResult<ApiResponse<AssistantAnswer>>> Ask(AskRequest request, CancellationToken ct) =>
        Success(await assistant.AskAsync(request, ct));

    /// <summary>
    /// Streams the answer as server-sent events: <c>sources</c> (citations), <c>delta</c> (text), <c>done</c>
    /// (final answer) or <c>error</c>. Errors before the stream starts use the normal JSON envelope.
    /// </summary>
    [HttpPost("ask/stream")]
    [EnableRateLimiting(RateLimitPolicies.Ai)]
    [Produces("text/event-stream")]
    public async Task AskStream(AskRequest request, [FromServices] IOptions<JsonOptions> jsonOptions, CancellationToken ct)
    {
        var json = jsonOptions.Value.JsonSerializerOptions;
        await using var events = assistant.AskStreamAsync(request, ct).GetAsyncEnumerator(ct);

        // Pull the first event before committing to a streaming response, so validation, quota and provider
        // errors still return the standard ApiResponse envelope with the right status code.
        if (!await events.MoveNextAsync()) return;

        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        try
        {
            do
            {
                var e = events.Current;
                await Response.WriteAsync($"event: {e.Type}\ndata: {JsonSerializer.Serialize(e, e.GetType(), json)}\n\n", ct);
                await Response.Body.FlushAsync(ct);
            } while (await events.MoveNextAsync());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var message = ex is SmartSupport.Application.Common.Exceptions.AppException app ? app.Message : "The answer couldn't be completed.";
            await Response.WriteAsync($"event: error\ndata: {JsonSerializer.Serialize(new { message }, json)}\n\n", ct);
        }
    }

    /// <summary>Token usage this month against the plan allowance, cost estimate and assistant outcomes.</summary>
    [HttpGet("usage")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<AiUsageSummaryDto>>> Usage(CancellationToken ct) =>
        Success(await usage.GetSummaryAsync(ct));
}
