using FluentValidation;
using SmartSupport.Application.Features.Tickets;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Knowledge;

public sealed record KnowledgeDocumentDto(
    Guid Id,
    string Title,
    string FileName,
    string ContentType,
    long SizeBytes,
    DocumentVisibility Visibility,
    DocumentStatus Status,
    string? ProcessingError,
    int ChunkCount,
    int Version,
    Guid? CategoryId,
    string? CategoryName,
    PersonDto? UploadedBy,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? IndexedAt);

public sealed record DocumentChunkDto(Guid Id, int ChunkIndex, string? Heading, int? PageNumber, int TokenCount, string Content);

public sealed record KnowledgeDocumentDetailDto(KnowledgeDocumentDto Document, IReadOnlyList<DocumentChunkDto> Chunks, int TotalChunks);

public sealed record DocumentCategoryDto(Guid Id, string Name, string? Description, int DocumentCount);

public sealed record KnowledgeStatsDto(int Total, int Indexed, int Processing, int Failed, int Chunks, long StorageBytes,
    int? MaxDocuments, int? MaxStorageMb);

public sealed class KnowledgeListQuery : PageQuery
{
    public DocumentStatus? Status { get; set; }
    public DocumentVisibility? Visibility { get; set; }
    public Guid? CategoryId { get; set; }
}

public sealed record UploadDocumentRequest(string? Title, DocumentVisibility Visibility, Guid? CategoryId);

/// <summary>An article written in the app (Markdown). Stored and indexed like an uploaded .md file.</summary>
public sealed record CreateArticleRequest(string Title, string Content, DocumentVisibility Visibility, Guid? CategoryId);

public sealed record UpdateDocumentRequest(string Title, DocumentVisibility Visibility, Guid? CategoryId);

public sealed record CreateDocumentCategoryRequest(string Name, string? Description);

/// <summary>Help center article as customers see it.</summary>
public sealed record HelpArticleSummaryDto(Guid Id, string Title, string? CategoryName, string Snippet, DateTime UpdatedAt);

public sealed record HelpArticleDto(Guid Id, string Title, string? CategoryName, DateTime UpdatedAt, IReadOnlyList<HelpArticleSectionDto> Sections);

public sealed record HelpArticleSectionDto(string? Heading, int? PageNumber, string Content);

public sealed class UploadDocumentRequestValidator : AbstractValidator<UploadDocumentRequest>
{
    public UploadDocumentRequestValidator()
    {
        RuleFor(x => x.Title).MaximumLength(200);
        RuleFor(x => x.Visibility).IsInEnum();
    }
}

public sealed class CreateArticleRequestValidator : AbstractValidator<CreateArticleRequest>
{
    public CreateArticleRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Content).NotEmpty().MaximumLength(200_000);
        RuleFor(x => x.Visibility).IsInEnum();
    }
}

public sealed class UpdateDocumentRequestValidator : AbstractValidator<UpdateDocumentRequest>
{
    public UpdateDocumentRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Visibility).IsInEnum();
    }
}

public sealed class CreateDocumentCategoryRequestValidator : AbstractValidator<CreateDocumentCategoryRequest>
{
    public CreateDocumentCategoryRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Description).MaximumLength(256);
    }
}
