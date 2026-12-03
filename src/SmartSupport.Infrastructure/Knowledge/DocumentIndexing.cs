using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartSupport.Application.Common.Ai;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Features.Knowledge;
using SmartSupport.Domain.Enums;
using SmartSupport.Infrastructure.Persistence;

namespace SmartSupport.Infrastructure.Knowledge;

public sealed class KnowledgeOptions
{
    public const string SectionName = "Knowledge";

    /// <summary>
    /// True (default): documents are indexed by a background worker so uploads return immediately.
    /// False: indexing runs inside the upload request (used by the integration tests).
    /// </summary>
    public bool BackgroundProcessing { get; set; } = true;
}

/// <summary>In-process queue feeding <see cref="DocumentIndexingWorker"/>. Pending documents are re-queued at startup.</summary>
public sealed class ChannelDocumentIndexingQueue : IDocumentIndexingQueue
{
    private readonly Channel<DocumentIndexingJob> _channel =
        Channel.CreateBounded<DocumentIndexingJob>(new BoundedChannelOptions(1_000) { FullMode = BoundedChannelFullMode.Wait });

    public ValueTask EnqueueAsync(DocumentIndexingJob job, CancellationToken ct = default) => _channel.Writer.WriteAsync(job, ct);

    public IAsyncEnumerable<DocumentIndexingJob> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

/// <summary>Runs the indexer in the caller's scope (tests and single-process tools).</summary>
public sealed class InlineDocumentIndexingQueue(IDocumentIndexer indexer) : IDocumentIndexingQueue
{
    public async ValueTask EnqueueAsync(DocumentIndexingJob job, CancellationToken ct = default) => await indexer.IndexAsync(job, ct);
}

public sealed class DocumentIndexingWorker(
    ChannelDocumentIndexingQueue queue,
    IServiceScopeFactory scopes,
    ILogger<DocumentIndexingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RequeueUnfinishedAsync(stoppingToken);

        await foreach (var job in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IDocumentIndexer>().IndexAsync(job, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // The indexer records failures on the document; this only catches infrastructure errors.
                logger.LogError(ex, "Indexing job for document {DocumentId} crashed", job.DocumentId);
            }
        }
    }

    /// <summary>Documents uploaded before a restart (or seeded) are still Pending/Processing: index them now.</summary>
    private async Task RequeueUnfinishedAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var pending = await db.KnowledgeDocuments.IgnoreQueryFilters([QueryFilters.Tenant])
                .Where(d => d.Status == DocumentStatus.Pending || d.Status == DocumentStatus.Processing)
                .OrderBy(d => d.CreatedAt)
                .Select(d => new DocumentIndexingJob(d.OrganizationId, d.Id))
                .ToListAsync(ct);
            foreach (var job in pending) await queue.EnqueueAsync(job, ct);
            if (pending.Count > 0) logger.LogInformation("Queued {Count} knowledge documents for indexing", pending.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not re-queue unfinished knowledge documents");
        }
    }
}
