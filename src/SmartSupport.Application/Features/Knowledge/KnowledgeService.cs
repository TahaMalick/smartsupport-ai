using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Ai;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Files;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Features.Tickets;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Knowledge;

public interface IKnowledgeService
{
    Task<PagedResult<KnowledgeDocumentDto>> ListAsync(KnowledgeListQuery query, CancellationToken ct = default);
    Task<KnowledgeDocumentDetailDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<KnowledgeStatsDto> GetStatsAsync(CancellationToken ct = default);
    Task<KnowledgeDocumentDto> UploadAsync(UploadDocumentRequest request, FileUpload file, CancellationToken ct = default);
    Task<KnowledgeDocumentDto> CreateArticleAsync(CreateArticleRequest request, CancellationToken ct = default);
    Task<KnowledgeDocumentDto> UpdateAsync(Guid id, UpdateDocumentRequest request, CancellationToken ct = default);
    Task<KnowledgeDocumentDto> ReindexAsync(Guid id, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<StoredFileStream> DownloadAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<DocumentCategoryDto>> ListCategoriesAsync(CancellationToken ct = default);
    Task<DocumentCategoryDto> CreateCategoryAsync(CreateDocumentCategoryRequest request, CancellationToken ct = default);
    Task DeleteCategoryAsync(Guid id, CancellationToken ct = default);

    /// <summary>Help center: indexed public documents, readable by every member of the organization.</summary>
    Task<PagedResult<HelpArticleSummaryDto>> ListHelpArticlesAsync(KnowledgeListQuery query, CancellationToken ct = default);
    Task<HelpArticleDto> GetHelpArticleAsync(Guid id, CancellationToken ct = default);
}

/// <summary>
/// Knowledge base management. Admins upload documents (PDF, DOCX, TXT, Markdown) or write articles;
/// agents can read everything; customers only see indexed public documents through the help center.
/// Indexing (extraction, chunking, embeddings) runs in the background after each change.
/// </summary>
internal sealed class KnowledgeService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IFileStorage storage,
    ITextExtractor extractor,
    IVectorStore vectors,
    IDocumentIndexingQueue queue,
    IAuditService audit,
    ILogger<KnowledgeService> logger) : IKnowledgeService
{
    private static readonly HashSet<string> KnowledgeExtensions = new(StringComparer.OrdinalIgnoreCase) { ".pdf", ".docx", ".txt", ".md" };

    private bool IsAdmin => currentUser.IsInRole(Roles.BusinessAdmin);
    private bool IsStaff => IsAdmin || currentUser.IsInRole(Roles.SupportAgent);

    // ================================================================ queries

    public async Task<PagedResult<KnowledgeDocumentDto>> ListAsync(KnowledgeListQuery query, CancellationToken ct = default)
    {
        EnsureStaff();
        var documents = db.KnowledgeDocuments.AsNoTracking();
        if (query.Status is { } status) documents = documents.Where(d => d.Status == status);
        if (query.Visibility is { } visibility) documents = documents.Where(d => d.Visibility == visibility);
        if (query.CategoryId is { } categoryId) documents = documents.Where(d => d.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            documents = documents.Where(d => d.Title.Contains(term) || d.FileName.Contains(term));
        }

        documents = (query.SortBy?.ToLowerInvariant()) switch
        {
            "title" => query.IsDescending ? documents.OrderByDescending(d => d.Title) : documents.OrderBy(d => d.Title),
            "size" => query.IsDescending ? documents.OrderByDescending(d => d.SizeBytes) : documents.OrderBy(d => d.SizeBytes),
            _ => query.IsDescending ? documents.OrderByDescending(d => d.CreatedAt) : documents.OrderBy(d => d.CreatedAt)
        };

        return await Project(documents).ToPagedResultAsync(query, ct);
    }

    public async Task<KnowledgeDocumentDetailDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        EnsureStaff();
        var document = await Project(db.KnowledgeDocuments.AsNoTracking().Where(d => d.Id == id)).FirstOrDefaultAsync(ct)
                       ?? throw NotFoundException.For("Document", id);
        var chunks = db.DocumentChunks.AsNoTracking().Where(c => c.DocumentId == id);
        var total = await chunks.CountAsync(ct);
        var preview = await chunks.OrderBy(c => c.ChunkIndex).Take(50)
            .Select(c => new DocumentChunkDto(c.Id, c.ChunkIndex, c.Heading, c.PageNumber, c.TokenCount, c.Content))
            .ToListAsync(ct);
        return new KnowledgeDocumentDetailDto(document, preview, total);
    }

    public async Task<KnowledgeStatsDto> GetStatsAsync(CancellationToken ct = default)
    {
        EnsureStaff();
        var orgId = currentUser.RequireOrganizationId();
        var byStatus = await db.KnowledgeDocuments.AsNoTracking()
            .GroupBy(d => d.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var sizes = await db.KnowledgeDocuments.AsNoTracking().Select(d => d.SizeBytes).ToListAsync(ct);
        var chunks = await db.DocumentChunks.AsNoTracking().CountAsync(ct);
        var plan = await db.Subscriptions.AsNoTracking().Where(s => s.OrganizationId == orgId)
            .Select(s => new { s.Plan!.MaxDocuments, s.Plan.MaxStorageMb }).FirstOrDefaultAsync(ct);

        int Count(params DocumentStatus[] statuses) => byStatus.Where(s => statuses.Contains(s.Status)).Sum(s => s.Count);
        return new KnowledgeStatsDto(byStatus.Sum(s => s.Count), Count(DocumentStatus.Indexed),
            Count(DocumentStatus.Pending, DocumentStatus.Processing), Count(DocumentStatus.Failed), chunks, sizes.Sum(),
            plan?.MaxDocuments, plan?.MaxStorageMb);
    }

    public async Task<StoredFileStream> DownloadAsync(Guid id, CancellationToken ct = default)
    {
        EnsureStaff();
        var document = await db.KnowledgeDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct)
                       ?? throw NotFoundException.For("Document", id);
        var stream = await storage.OpenReadAsync(document.StorageKey, ct)
                     ?? throw new NotFoundException("The stored file is missing. Upload the document again.");
        return new StoredFileStream(stream, document.FileName, document.ContentType);
    }

    // ================================================================ commands

    public async Task<KnowledgeDocumentDto> UploadAsync(UploadDocumentRequest request, FileUpload file, CancellationToken ct = default)
    {
        EnsureAdmin();
        var fileName = FileUploadRules.SafeFileName(file.FileName);
        if (!KnowledgeExtensions.Contains(Path.GetExtension(fileName)) || !extractor.Supports(fileName))
            throw ValidationException.For("file", "Knowledge documents must be PDF, DOCX, TXT or Markdown (.md) files.");
        var contentType = await FileUploadRules.ValidateAsync(file, ct);

        await using var source = file.OpenReadStream();
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer, ct);

        var title = string.IsNullOrWhiteSpace(request.Title) ? Path.GetFileNameWithoutExtension(fileName) : request.Title.Trim();
        return await StoreAsync(title, fileName, contentType, buffer.ToArray(), request.Visibility, request.CategoryId, ct);
    }

    public async Task<KnowledgeDocumentDto> CreateArticleAsync(CreateArticleRequest request, CancellationToken ct = default)
    {
        EnsureAdmin();
        var title = request.Title.Trim();
        var markdown = $"# {title}\n\n{request.Content.Trim()}\n";
        var fileName = FileUploadRules.SafeFileName($"{Slug(title)}.md");
        return await StoreAsync(title, fileName, "text/markdown", Encoding.UTF8.GetBytes(markdown), request.Visibility,
            request.CategoryId, ct);
    }

    public async Task<KnowledgeDocumentDto> UpdateAsync(Guid id, UpdateDocumentRequest request, CancellationToken ct = default)
    {
        EnsureAdmin();
        var orgId = currentUser.RequireOrganizationId();
        var document = await LoadAsync(id, ct);
        await EnsureCategoryAsync(request.CategoryId, ct);

        var visibilityChanged = document.Visibility != request.Visibility;
        document.Title = request.Title.Trim();
        document.Visibility = request.Visibility;
        document.CategoryId = request.CategoryId;
        audit.Record("knowledge.document_updated", nameof(KnowledgeDocument), id.ToString(), new { request.Visibility });
        await db.SaveChangesAsync(ct);

        if (visibilityChanged && document.Status == DocumentStatus.Indexed)
            await vectors.SetVisibilityAsync(orgId, id, request.Visibility, ct);

        return await ProjectOneAsync(id, ct);
    }

    public async Task<KnowledgeDocumentDto> ReindexAsync(Guid id, CancellationToken ct = default)
    {
        EnsureAdmin();
        var orgId = currentUser.RequireOrganizationId();
        var document = await LoadAsync(id, ct);
        if (document.Status == DocumentStatus.Processing)
            throw new ConflictException("This document is being indexed right now.");

        document.Status = DocumentStatus.Pending;
        document.ProcessingError = null;
        await db.SaveChangesAsync(ct);
        await queue.EnqueueAsync(new DocumentIndexingJob(orgId, id), ct);
        return await ProjectOneAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        EnsureAdmin();
        var orgId = currentUser.RequireOrganizationId();
        var document = await LoadAsync(id, ct);

        // Vectors and chunks go first so the assistant can never cite a deleted document.
        await vectors.DeleteDocumentAsync(orgId, id, ct);
        await db.DocumentChunks.Where(c => c.DocumentId == id).ExecuteDeleteAsync(ct);
        db.KnowledgeDocuments.Remove(document); // soft delete via the interceptor
        audit.Record("knowledge.document_deleted", nameof(KnowledgeDocument), id.ToString(), new { document.Title });
        await db.SaveChangesAsync(ct);

        try
        {
            await storage.DeleteAsync(document.StorageKey, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Deleting the stored file of document {DocumentId} failed", id);
        }
    }

    // ================================================================ categories

    public async Task<IReadOnlyList<DocumentCategoryDto>> ListCategoriesAsync(CancellationToken ct = default) =>
        await db.DocumentCategories.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new DocumentCategoryDto(c.Id, c.Name, c.Description,
                db.KnowledgeDocuments.Count(d => d.CategoryId == c.Id)))
            .ToListAsync(ct);

    public async Task<DocumentCategoryDto> CreateCategoryAsync(CreateDocumentCategoryRequest request, CancellationToken ct = default)
    {
        EnsureAdmin();
        var name = request.Name.Trim();
        if (await db.DocumentCategories.AnyAsync(c => c.Name == name, ct))
            throw new ConflictException($"A category named '{name}' already exists.");

        var category = new DocumentCategory
        {
            OrganizationId = currentUser.RequireOrganizationId(),
            Name = name,
            Description = request.Description?.Trim()
        };
        db.DocumentCategories.Add(category);
        await db.SaveChangesAsync(ct);
        return new DocumentCategoryDto(category.Id, category.Name, category.Description, 0);
    }

    public async Task DeleteCategoryAsync(Guid id, CancellationToken ct = default)
    {
        EnsureAdmin();
        var category = await db.DocumentCategories.FirstOrDefaultAsync(c => c.Id == id, ct)
                       ?? throw NotFoundException.For("Category", id);
        await db.KnowledgeDocuments.Where(d => d.CategoryId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.CategoryId, (Guid?)null), ct);
        db.DocumentCategories.Remove(category);
        await db.SaveChangesAsync(ct);
    }

    // ================================================================ help center

    public async Task<PagedResult<HelpArticleSummaryDto>> ListHelpArticlesAsync(KnowledgeListQuery query, CancellationToken ct = default)
    {
        await EnsureHelpCenterEnabledAsync(ct);
        var documents = PublicDocuments();
        if (query.CategoryId is { } categoryId) documents = documents.Where(d => d.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            documents = documents.Where(d => d.Title.Contains(term) ||
                db.DocumentChunks.Any(c => c.DocumentId == d.Id && c.Content.Contains(term)));
        }

        var page = await documents
            .OrderBy(d => d.Title)
            .Select(d => new HelpArticleSummaryDto(
                d.Id,
                d.Title,
                d.Category == null ? null : d.Category.Name,
                db.DocumentChunks.Where(c => c.DocumentId == d.Id).OrderBy(c => c.ChunkIndex).Select(c => c.Content).FirstOrDefault() ?? "",
                d.UpdatedAt ?? d.CreatedAt))
            .ToPagedResultAsync(query, ct);

        return new PagedResult<HelpArticleSummaryDto>
        {
            Items = page.Items.Select(i => i with { Snippet = Snippet(i.Snippet, i.Title) }).ToList(),
            Page = page.Page,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount
        };
    }

    public async Task<HelpArticleDto> GetHelpArticleAsync(Guid id, CancellationToken ct = default)
    {
        await EnsureHelpCenterEnabledAsync(ct);
        var document = await PublicDocuments().Where(d => d.Id == id)
                           .Select(d => new { d.Id, d.Title, Category = d.Category == null ? null : d.Category.Name, Updated = d.UpdatedAt ?? d.CreatedAt })
                           .FirstOrDefaultAsync(ct)
                       ?? throw NotFoundException.For("Article", id);

        var chunks = await db.DocumentChunks.AsNoTracking()
            .Where(c => c.DocumentId == id)
            .OrderBy(c => c.ChunkIndex)
            .Select(c => new { c.Heading, c.PageNumber, c.Content })
            .ToListAsync(ct);

        // Chunks overlap slightly for retrieval; for reading, merge consecutive chunks of the same section.
        var sections = new List<HelpArticleSectionDto>();
        foreach (var chunk in chunks)
        {
            var last = sections.LastOrDefault();
            if (last is not null && last.Heading == chunk.Heading && last.PageNumber == chunk.PageNumber)
                sections[^1] = last with { Content = MergeOverlap(last.Content, chunk.Content) };
            else
                sections.Add(new HelpArticleSectionDto(chunk.Heading, chunk.PageNumber, chunk.Content));
        }

        return new HelpArticleDto(document.Id, document.Title, document.Category, document.Updated, sections);
    }

    // ================================================================ helpers

    private async Task<KnowledgeDocumentDto> StoreAsync(string title, string fileName, string contentType, byte[] content,
        DocumentVisibility visibility, Guid? categoryId, CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        var userId = currentUser.RequireUserId();
        await EnsureCategoryAsync(categoryId, ct);
        await EnsureWithinPlanAsync(orgId, content.LongLength, ct);

        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        var duplicate = await db.KnowledgeDocuments.AsNoTracking()
            .Where(d => d.ContentHash == hash).Select(d => d.Title).FirstOrDefaultAsync(ct);
        if (duplicate is not null)
            throw new ConflictException($"This file is already in the knowledge base as '{duplicate}'.");

        var document = new KnowledgeDocument
        {
            OrganizationId = orgId,
            Title = title.Length > 200 ? title[..200] : title,
            FileName = fileName,
            ContentType = contentType,
            SizeBytes = content.LongLength,
            ContentHash = hash,
            Visibility = visibility,
            CategoryId = categoryId,
            Status = DocumentStatus.Pending,
            UploadedById = userId
        };
        document.StorageKey = $"{orgId:N}/knowledge/{document.Id:N}/{fileName}";

        using (var stream = new MemoryStream(content, writable: false))
            await storage.SaveAsync(document.StorageKey, stream, ct);

        db.KnowledgeDocuments.Add(document);
        audit.Record("knowledge.document_added", nameof(KnowledgeDocument), document.Id.ToString(), new { document.Title, document.Visibility });
        await db.SaveChangesAsync(ct);

        await queue.EnqueueAsync(new DocumentIndexingJob(orgId, document.Id), ct);
        return await ProjectOneAsync(document.Id, ct);
    }

    private async Task EnsureWithinPlanAsync(Guid orgId, long newBytes, CancellationToken ct)
    {
        var plan = await db.Subscriptions.AsNoTracking().Where(s => s.OrganizationId == orgId)
            .Select(s => new { s.Plan!.MaxDocuments, s.Plan.MaxStorageMb }).FirstOrDefaultAsync(ct);
        if (plan is null) return;

        if (plan.MaxDocuments is { } maxDocuments && await db.KnowledgeDocuments.CountAsync(ct) >= maxDocuments)
            throw new ForbiddenException($"Your plan allows {maxDocuments} knowledge documents. Upgrade or remove documents to add more.");

        if (plan.MaxStorageMb is { } maxMb)
        {
            var used = (await db.KnowledgeDocuments.Select(d => d.SizeBytes).ToListAsync(ct)).Sum();
            if (used + newBytes > maxMb * 1024L * 1024L)
                throw new ForbiddenException($"Your plan includes {maxMb} MB of knowledge storage. Upgrade or remove documents to add more.");
        }
    }

    private async Task EnsureCategoryAsync(Guid? categoryId, CancellationToken ct)
    {
        if (categoryId is { } id && !await db.DocumentCategories.AnyAsync(c => c.Id == id, ct))
            throw ValidationException.For("categoryId", "The category doesn't exist.");
    }

    private async Task EnsureHelpCenterEnabledAsync(CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        var enabled = await db.OrganizationSettings.AsNoTracking().Where(s => s.OrganizationId == orgId)
            .Select(s => (bool?)s.HelpCenterEnabled).FirstOrDefaultAsync(ct) ?? true;
        if (!enabled && !IsStaff) throw new ForbiddenException("The help center isn't available.");
    }

    private IQueryable<KnowledgeDocument> PublicDocuments() =>
        db.KnowledgeDocuments.AsNoTracking()
            .Where(d => d.Status == DocumentStatus.Indexed && d.Visibility == DocumentVisibility.Public);

    private async Task<KnowledgeDocument> LoadAsync(Guid id, CancellationToken ct) =>
        await db.KnowledgeDocuments.FirstOrDefaultAsync(d => d.Id == id, ct) ?? throw NotFoundException.For("Document", id);

    private async Task<KnowledgeDocumentDto> ProjectOneAsync(Guid id, CancellationToken ct) =>
        await Project(db.KnowledgeDocuments.AsNoTracking().Where(d => d.Id == id)).FirstAsync(ct);

    private IQueryable<KnowledgeDocumentDto> Project(IQueryable<KnowledgeDocument> documents) =>
        documents.Select(d => new KnowledgeDocumentDto(
            d.Id, d.Title, d.FileName, d.ContentType, d.SizeBytes, d.Visibility, d.Status, d.ProcessingError,
            d.ChunkCount, d.Version, d.CategoryId, d.Category == null ? null : d.Category.Name,
            db.Users.Where(u => u.Id == d.UploadedById)
                .Select(u => new PersonDto(u.Id, u.FirstName + " " + u.LastName, u.Email, u.AvatarUrl)).FirstOrDefault(),
            d.CreatedAt, d.UpdatedAt, d.IndexedAt));

    private void EnsureStaff()
    {
        if (!IsStaff) throw new ForbiddenException("Only team members can manage the knowledge base.");
    }

    private void EnsureAdmin()
    {
        if (!IsAdmin) throw new ForbiddenException("Only admins can change the knowledge base.");
    }

    private static string Snippet(string content, string title)
    {
        var text = content.ReplaceLineEndings(" ").Trim();
        if (text.StartsWith(title, StringComparison.OrdinalIgnoreCase)) text = text[title.Length..].TrimStart(' ', '-', ':');
        return text.Length <= 200 ? text : text[..197].TrimEnd() + "…";
    }

    private static string MergeOverlap(string previous, string next)
    {
        // The chunker repeats up to ~200 characters of the previous chunk at the start of the next one.
        for (var length = Math.Min(previous.Length, Math.Min(next.Length, 400)); length >= 20; length--)
        {
            if (previous.EndsWith(next[..length], StringComparison.Ordinal))
                return previous + next[length..];
        }
        return previous + "\n\n" + next;
    }

    private static string Slug(string title)
    {
        var slug = new string(title.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());
        while (slug.Contains("--")) slug = slug.Replace("--", "-");
        slug = slug.Trim('-');
        return slug.Length == 0 ? "article" : slug.Length > 80 ? slug[..80] : slug;
    }
}
