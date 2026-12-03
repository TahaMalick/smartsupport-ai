using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSupport.Application.Common.Ai;
using SmartSupport.Application.Common.Files;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Features.Assistant;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Application.Features.Knowledge;

public interface IDocumentIndexer
{
    /// <summary>Extracts, chunks and embeds one document, replacing any previous chunks and vectors.</summary>
    Task IndexAsync(DocumentIndexingJob job, CancellationToken ct = default);
}

internal sealed class DocumentIndexer(
    IApplicationDbContext db,
    ITenantProvider tenant,
    IFileStorage storage,
    ITextExtractor extractor,
    IAiClient ai,
    IVectorStore vectors,
    IAiUsageService usage,
    TimeProvider clock,
    ILogger<DocumentIndexer> logger) : IDocumentIndexer
{
    private const int EmbeddingBatchSize = 64;
    private const long MaxBytes = FileUploadRules.MaxFileBytes;

    public async Task IndexAsync(DocumentIndexingJob job, CancellationToken ct = default)
    {
        // Background jobs have no signed-in user: scope every query and write to the job's tenant.
        if (tenant.TenantId != job.OrganizationId) tenant.UseTenant(job.OrganizationId);

        var document = await db.KnowledgeDocuments.FirstOrDefaultAsync(
            d => d.Id == job.DocumentId && d.OrganizationId == job.OrganizationId, ct);
        if (document is null) return; // deleted meanwhile

        document.Status = DocumentStatus.Processing;
        document.ProcessingError = null;
        await db.SaveChangesAsync(ct);

        try
        {
            var chunks = await ExtractAndChunkAsync(document, ct);
            await usage.EnsureWithinQuotaAsync(job.OrganizationId, ct);
            var embeddings = await EmbedAsync(job.OrganizationId, chunks, ct);

            // Replace the previous version's chunks and vectors.
            await vectors.DeleteDocumentAsync(job.OrganizationId, document.Id, ct);
            await db.DocumentChunks.Where(c => c.DocumentId == document.Id).ExecuteDeleteAsync(ct);

            var entities = chunks.Select((c, i) => new DocumentChunk
            {
                OrganizationId = job.OrganizationId,
                DocumentId = document.Id,
                ChunkIndex = i,
                Content = c.Content,
                Heading = c.Heading,
                PageNumber = c.PageNumber,
                TokenCount = c.TokenCount,
                EmbeddingModel = ai.EmbeddingModel
            }).ToList();
            db.DocumentChunks.AddRange(entities);
            await db.SaveChangesAsync(ct);

            await vectors.UpsertAsync(job.OrganizationId, document.Id, document.Visibility,
                entities.Select((e, i) => new VectorRecord(e.Id, embeddings[i])).ToList(), ct);

            var wasIndexedBefore = document.IndexedAt is not null;
            document.Status = DocumentStatus.Indexed;
            document.ChunkCount = entities.Count;
            document.IndexedAt = clock.GetUtcNow().UtcDateTime;
            if (wasIndexedBefore) document.Version++;
            await db.SaveChangesAsync(ct);

            logger.LogInformation("Indexed document {DocumentId} ({Chunks} chunks) for organization {OrganizationId}",
                document.Id, entities.Count, job.OrganizationId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Indexing document {DocumentId} failed", document.Id);
            db.ChangeTrackerClear();
            var failed = await db.KnowledgeDocuments.FirstOrDefaultAsync(d => d.Id == document.Id, ct);
            if (failed is null) return;
            failed.Status = DocumentStatus.Failed;
            failed.ProcessingError = FriendlyError(ex);
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task<IReadOnlyList<ChunkDraft>> ExtractAndChunkAsync(KnowledgeDocument document, CancellationToken ct)
    {
        await using var stored = await storage.OpenReadAsync(document.StorageKey, ct)
                                 ?? throw new IndexingException("The stored file is missing. Upload the document again.");
        using var buffer = new MemoryStream();
        await stored.CopyToAsync(buffer, ct);
        if (buffer.Length > MaxBytes) throw new IndexingException("The file is larger than 10 MB.");
        buffer.Position = 0;

        IReadOnlyList<ExtractedSection> sections;
        try
        {
            sections = await extractor.ExtractAsync(buffer, document.FileName, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not IndexingException)
        {
            throw new IndexingException("The file couldn't be read. Check that it isn't damaged or password-protected.", ex);
        }

        var chunks = TextChunker.Chunk(sections);
        if (chunks.Count == 0)
            throw new IndexingException("No readable text was found. Scanned PDFs need to be converted to text (OCR) first.");
        return chunks;
    }

    private async Task<IReadOnlyList<float[]>> EmbedAsync(Guid orgId, IReadOnlyList<ChunkDraft> chunks, CancellationToken ct)
    {
        var vectors = new List<float[]>(chunks.Count);
        foreach (var batch in chunks.Chunk(EmbeddingBatchSize))
        {
            var inputs = batch.Select(c => c.Heading is null ? c.Content : $"{c.Heading}\n{c.Content}").ToList();
            var stopwatch = Stopwatch.StartNew();
            AiEmbeddingResult result;
            try
            {
                result = await ai.EmbedAsync(inputs, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await usage.RecordAsync(orgId, null, null, AiOperation.Embedding, ai.EmbeddingModel, 0, 0,
                    (int)stopwatch.ElapsedMilliseconds, false, ct);
                throw new IndexingException("The embedding service is unavailable. Try re-indexing later.", ex);
            }

            if (result.Vectors.Count != inputs.Count)
                throw new IndexingException("The embedding service returned an unexpected response.");
            await usage.RecordAsync(orgId, null, null, AiOperation.Embedding, result.Model, result.PromptTokens, 0,
                (int)stopwatch.ElapsedMilliseconds, true, ct);
            vectors.AddRange(result.Vectors);
        }
        return vectors;
    }

    private static string FriendlyError(Exception ex)
    {
        var message = ex switch
        {
            IndexingException => ex.Message,
            AiQuotaExceededException => ex.Message,
            _ => "Indexing failed unexpectedly. Try again, and contact support if it keeps failing."
        };
        return message.Length > 2000 ? message[..2000] : message;
    }

    private sealed class IndexingException(string message, Exception? inner = null) : Exception(message, inner);
}

internal static class DbContextExtensions
{
    /// <summary>Drops tracked entities after a failed unit of work so the failure status can still be saved.</summary>
    public static void ChangeTrackerClear(this IApplicationDbContext db)
    {
        if (db is DbContext context) context.ChangeTracker.Clear();
    }
}
