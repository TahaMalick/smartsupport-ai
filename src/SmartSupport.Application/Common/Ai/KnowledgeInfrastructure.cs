using SmartSupport.Domain.Enums;

namespace SmartSupport.Application.Common.Ai;

public sealed record VectorRecord(Guid ChunkId, float[] Vector);

public sealed record VectorMatch(Guid ChunkId, double Score);

/// <summary>
/// Stores chunk embeddings and runs similarity search. Every method takes the organization explicitly
/// and every query filters on it, so one tenant's vectors can never be returned to another.
/// </summary>
public interface IVectorStore
{
    string Name { get; }

    Task UpsertAsync(Guid organizationId, Guid documentId, DocumentVisibility visibility,
        IReadOnlyList<VectorRecord> records, CancellationToken ct = default);

    Task DeleteDocumentAsync(Guid organizationId, Guid documentId, CancellationToken ct = default);

    Task SetVisibilityAsync(Guid organizationId, Guid documentId, DocumentVisibility visibility, CancellationToken ct = default);

    /// <summary>Highest cosine similarity first. Internal documents are only searched when <paramref name="includeInternal"/>.</summary>
    Task<IReadOnlyList<VectorMatch>> SearchAsync(Guid organizationId, float[] query, int topK, bool includeInternal,
        CancellationToken ct = default);
}

public sealed record ExtractedSection(string Text, int? PageNumber, string? Heading);

/// <summary>Turns an uploaded document (PDF, DOCX, TXT, Markdown) into plain-text sections.</summary>
public interface ITextExtractor
{
    bool Supports(string fileName);

    Task<IReadOnlyList<ExtractedSection>> ExtractAsync(Stream content, string fileName, CancellationToken ct = default);
}

public sealed record DocumentIndexingJob(Guid OrganizationId, Guid DocumentId);

/// <summary>Hands documents to the indexer: a background worker in the app, inline in tests.</summary>
public interface IDocumentIndexingQueue
{
    ValueTask EnqueueAsync(DocumentIndexingJob job, CancellationToken ct = default);
}

public static class VectorMath
{
    public static double Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length || a.Length == 0) return 0;
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        return na == 0 || nb == 0 ? 0 : dot / (Math.Sqrt(na) * Math.Sqrt(nb));
    }

    public static float[] Normalize(float[] v)
    {
        double sum = 0;
        foreach (var x in v) sum += x * x;
        if (sum == 0) return v;
        var len = (float)Math.Sqrt(sum);
        for (var i = 0; i < v.Length; i++) v[i] /= len;
        return v;
    }

    public static byte[] ToBytes(float[] v)
    {
        var bytes = new byte[v.Length * sizeof(float)];
        Buffer.BlockCopy(v, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public static float[] FromBytes(byte[] bytes)
    {
        var v = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, v, 0, v.Length * sizeof(float));
        return v;
    }
}
