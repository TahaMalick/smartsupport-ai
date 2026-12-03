using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using SmartSupport.Application.Common.Ai;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Infrastructure.Knowledge;

/// <summary>
/// pgvector store (PostgreSQL). Used when ConnectionStrings:VectorDb is set. Cosine distance with an HNSW
/// index; every statement filters on organization_id, which comes from the server, never from the client.
/// </summary>
public sealed class PgVectorStore(NpgsqlDataSource dataSource, IAiClient ai, ILogger<PgVectorStore> logger) : IVectorStore, IAsyncDisposable
{
    private readonly SemaphoreSlim _schemaLock = new(1, 1);
    private bool _schemaReady;

    public string Name => "pgvector";

    public async Task UpsertAsync(Guid organizationId, Guid documentId, DocumentVisibility visibility,
        IReadOnlyList<VectorRecord> records, CancellationToken ct = default)
    {
        if (records.Count == 0) return;
        await EnsureSchemaAsync(ct);

        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        foreach (var record in records)
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO chunk_embeddings (chunk_id, organization_id, document_id, visibility, embedding)
                VALUES (@chunk, @org, @doc, @visibility, @embedding::vector)
                ON CONFLICT (chunk_id) DO UPDATE
                SET organization_id = EXCLUDED.organization_id, document_id = EXCLUDED.document_id,
                    visibility = EXCLUDED.visibility, embedding = EXCLUDED.embedding
                """, connection, transaction);
            command.Parameters.AddWithValue("chunk", record.ChunkId);
            command.Parameters.AddWithValue("org", organizationId);
            command.Parameters.AddWithValue("doc", documentId);
            command.Parameters.AddWithValue("visibility", visibility.ToString());
            command.Parameters.AddWithValue("embedding", Literal(record.Vector));
            await command.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
    }

    public async Task DeleteDocumentAsync(Guid organizationId, Guid documentId, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        await using var command = dataSource.CreateCommand(
            "DELETE FROM chunk_embeddings WHERE organization_id = @org AND document_id = @doc");
        command.Parameters.AddWithValue("org", organizationId);
        command.Parameters.AddWithValue("doc", documentId);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task SetVisibilityAsync(Guid organizationId, Guid documentId, DocumentVisibility visibility, CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        await using var command = dataSource.CreateCommand(
            "UPDATE chunk_embeddings SET visibility = @visibility WHERE organization_id = @org AND document_id = @doc");
        command.Parameters.AddWithValue("visibility", visibility.ToString());
        command.Parameters.AddWithValue("org", organizationId);
        command.Parameters.AddWithValue("doc", documentId);
        await command.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<VectorMatch>> SearchAsync(Guid organizationId, float[] query, int topK, bool includeInternal,
        CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct);
        await using var command = dataSource.CreateCommand(
            """
            SELECT chunk_id, 1 - (embedding <=> @query::vector) AS score
            FROM chunk_embeddings
            WHERE organization_id = @org AND (@internal OR visibility = 'Public')
            ORDER BY embedding <=> @query::vector
            LIMIT @k
            """);
        command.Parameters.AddWithValue("query", Literal(query));
        command.Parameters.AddWithValue("org", organizationId);
        command.Parameters.AddWithValue("internal", includeInternal);
        command.Parameters.AddWithValue("k", Math.Clamp(topK, 1, 50));

        var matches = new List<VectorMatch>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            matches.Add(new VectorMatch(reader.GetGuid(0), reader.GetDouble(1)));
        return matches;
    }

    /// <summary>Creates the extension, table and indexes if the init script hasn't (e.g. a managed Azure database).</summary>
    private async Task EnsureSchemaAsync(CancellationToken ct)
    {
        if (_schemaReady) return;
        await _schemaLock.WaitAsync(ct);
        try
        {
            if (_schemaReady) return;
            var dimensions = ai.EmbeddingDimensions;
            await using var command = dataSource.CreateCommand(
                $"""
                CREATE EXTENSION IF NOT EXISTS vector;
                CREATE TABLE IF NOT EXISTS chunk_embeddings (
                    chunk_id        uuid PRIMARY KEY,
                    organization_id uuid NOT NULL,
                    document_id     uuid NOT NULL,
                    visibility      varchar(16) NOT NULL DEFAULT 'Public',
                    embedding       vector({dimensions}) NOT NULL,
                    created_at      timestamptz NOT NULL DEFAULT now()
                );
                CREATE INDEX IF NOT EXISTS ix_chunk_embeddings_org_doc ON chunk_embeddings (organization_id, document_id);
                CREATE INDEX IF NOT EXISTS ix_chunk_embeddings_hnsw ON chunk_embeddings USING hnsw (embedding vector_cosine_ops);
                """);
            await command.ExecuteNonQueryAsync(ct);
            _schemaReady = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Preparing the pgvector schema failed");
            throw new AiUnavailableException("The knowledge search service is unavailable right now.");
        }
        finally
        {
            _schemaLock.Release();
        }
    }

    private static string Literal(float[] vector)
    {
        var sb = new StringBuilder(vector.Length * 10).Append('[');
        for (var i = 0; i < vector.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(vector[i].ToString("R", CultureInfo.InvariantCulture));
        }
        return sb.Append(']').ToString();
    }

    public async ValueTask DisposeAsync()
    {
        _schemaLock.Dispose();
        await Task.CompletedTask;
    }
}

/// <summary>
/// Development fallback when no vector database is configured: vectors are stored on the chunk rows in the main
/// database and similarity is computed in memory over the tenant's chunks. Fine for a few thousand chunks;
/// configure ConnectionStrings:VectorDb (pgvector) for production.
/// </summary>
public sealed class SqlVectorStore(IApplicationDbContext db) : IVectorStore
{
    private const int MaxScannedChunks = 20_000;

    public string Name => "Database (development fallback)";

    public async Task UpsertAsync(Guid organizationId, Guid documentId, DocumentVisibility visibility,
        IReadOnlyList<VectorRecord> records, CancellationToken ct = default)
    {
        var byId = records.ToDictionary(r => r.ChunkId, r => r.Vector);
        var ids = byId.Keys.ToList();
        var chunks = await db.DocumentChunks
            .Where(c => c.OrganizationId == organizationId && c.DocumentId == documentId && ids.Contains(c.Id))
            .ToListAsync(ct);
        foreach (var chunk in chunks) chunk.Embedding = VectorMath.ToBytes(byId[chunk.Id]);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteDocumentAsync(Guid organizationId, Guid documentId, CancellationToken ct = default) =>
        await db.DocumentChunks
            .Where(c => c.OrganizationId == organizationId && c.DocumentId == documentId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Embedding, (byte[]?)null), ct);

    // Visibility is read from the document row at search time.
    public Task SetVisibilityAsync(Guid organizationId, Guid documentId, DocumentVisibility visibility, CancellationToken ct = default) =>
        Task.CompletedTask;

    public async Task<IReadOnlyList<VectorMatch>> SearchAsync(Guid organizationId, float[] query, int topK, bool includeInternal,
        CancellationToken ct = default)
    {
        var rows = await db.DocumentChunks.AsNoTracking()
            .Where(c => c.OrganizationId == organizationId && c.Embedding != null)
            .Join(db.KnowledgeDocuments.AsNoTracking().Where(d =>
                    d.OrganizationId == organizationId && d.Status == DocumentStatus.Indexed &&
                    (includeInternal || d.Visibility == DocumentVisibility.Public)),
                c => c.DocumentId, d => d.Id, (c, d) => new { c.Id, c.Embedding })
            .Take(MaxScannedChunks)
            .ToListAsync(ct);

        return rows
            .Select(r => new VectorMatch(r.Id, VectorMath.Cosine(query, VectorMath.FromBytes(r.Embedding!))))
            .OrderByDescending(m => m.Score)
            .Take(Math.Clamp(topK, 1, 50))
            .ToList();
    }
}
