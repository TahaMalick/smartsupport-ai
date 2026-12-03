using SmartSupport.Domain.Common;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Domain.Entities;

public class KnowledgeDocument : TenantEntity, ISoftDelete
{
    public string Title { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string StorageKey { get; set; } = string.Empty;

    /// <summary>SHA-256 of the file; used to skip re-indexing identical uploads.</summary>
    public string ContentHash { get; set; } = string.Empty;

    public Guid? CategoryId { get; set; }
    public DocumentCategory? Category { get; set; }

    /// <summary>Public documents feed the help center and the customer-facing bot; Internal ones only agents.</summary>
    public DocumentVisibility Visibility { get; set; } = DocumentVisibility.Public;

    public DocumentStatus Status { get; set; } = DocumentStatus.Pending;
    public string? ProcessingError { get; set; }
    public int ChunkCount { get; set; }
    public int Version { get; set; } = 1;
    public DateTime? IndexedAt { get; set; }
    public Guid UploadedById { get; set; }

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }

    public ICollection<DocumentChunk> Chunks { get; set; } = [];
}

public class DocumentCategory : TenantEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}

/// <summary>
/// Chunk text and metadata live in SQL Server. The embedding vector lives in PostgreSQL/pgvector
/// (keyed by this Id and always stored with OrganizationId so vector search is tenant-filtered) or,
/// when no vector database is configured, in <see cref="Embedding"/> for local development.
/// </summary>
public class DocumentChunk : TenantEntity
{
    public Guid DocumentId { get; set; }
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = string.Empty;
    public int TokenCount { get; set; }
    public int? PageNumber { get; set; }
    public string? Heading { get; set; }

    /// <summary>float32 little-endian vector; only used by the SQL fallback vector store.</summary>
    public byte[]? Embedding { get; set; }

    public string? EmbeddingModel { get; set; }
}
