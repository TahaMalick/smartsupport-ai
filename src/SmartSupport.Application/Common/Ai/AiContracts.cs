using SmartSupport.Application.Common.Exceptions;

namespace SmartSupport.Application.Common.Ai;

public enum AiRole { System, User, Assistant }

public sealed record AiMessage(AiRole Role, string Content);

public sealed record AiChatRequest(IReadOnlyList<AiMessage> Messages, int MaxOutputTokens = 600, double Temperature = 0.2);

public sealed record AiChatResult(string Content, string Model, int PromptTokens, int CompletionTokens);

public sealed record AiEmbeddingResult(IReadOnlyList<float[]> Vectors, string Model, int PromptTokens);

/// <summary>One step of a streamed completion: text deltas followed by exactly one <see cref="AiStreamCompleted"/>.</summary>
public abstract record AiStreamEvent;

public sealed record AiStreamDelta(string Text) : AiStreamEvent;

public sealed record AiStreamCompleted(AiChatResult Result) : AiStreamEvent;

/// <summary>
/// Large-language-model provider. The production implementation calls OpenAI; when no API key is
/// configured a clearly labelled development mock is used instead (see <see cref="IsDevelopmentMock"/>).
/// </summary>
public interface IAiClient
{
    string ProviderName { get; }

    /// <summary>True for the offline development provider. Its answers are labelled as such in the UI.</summary>
    bool IsDevelopmentMock { get; }

    string ChatModel { get; }
    string EmbeddingModel { get; }
    int EmbeddingDimensions { get; }

    /// <summary>
    /// Similarity threshold to use instead of the tenant's setting, for providers whose scores live on a
    /// different scale (the mock's lexical vectors score lower than real embeddings). Null = use the setting.
    /// </summary>
    double? RelevanceThresholdOverride { get; }

    Task<AiChatResult> CompleteAsync(AiChatRequest request, CancellationToken ct = default);

    IAsyncEnumerable<AiStreamEvent> StreamAsync(AiChatRequest request, CancellationToken ct = default);

    /// <summary>Returns one unit-length vector per input, in input order.</summary>
    Task<AiEmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken ct = default);
}

/// <summary>The AI provider failed or timed out. Callers fall back to a human agent.</summary>
public sealed class AiUnavailableException(string message) : AppException(message, 503);

/// <summary>The organization has used its monthly AI token allowance.</summary>
public sealed class AiQuotaExceededException(string message) : AppException(message, 429);

public static class TokenEstimator
{
    /// <summary>~4 characters per token for English text; used for chunk sizing and mock usage figures.</summary>
    public static int Estimate(string? text) => string.IsNullOrEmpty(text) ? 0 : Math.Max(1, (text.Length + 3) / 4);
}
