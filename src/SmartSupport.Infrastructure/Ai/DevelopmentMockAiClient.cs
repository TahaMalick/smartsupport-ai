using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using SmartSupport.Application.Common.Ai;

namespace SmartSupport.Infrastructure.Ai;

/// <summary>
/// DEVELOPMENT MOCK — used only when no OpenAI API key is configured, so the product runs offline.
/// It is not a language model:
/// - embeddings are lexical (hashed word and word-pair counts), so retrieval still finds passages that
///   share words with the question;
/// - answers are extractive: the sentences of the retrieved sources that best match the question,
///   with their source numbers, prefixed with a label that says this is the development mock.
/// Usage is recorded with estimated token counts and zero cost.
/// </summary>
public sealed partial class DevelopmentMockAiClient : IAiClient
{
    public const string Label = "[Development mock — no OpenAI key configured]";
    private const int Dimensions = 1536;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "and", "are", "as", "at", "be", "by", "can", "do", "does", "for", "from", "how", "i", "if", "in",
        "is", "it", "its", "me", "my", "of", "on", "or", "our", "so", "that", "the", "this", "to", "was", "we",
        "what", "when", "where", "which", "who", "why", "will", "with", "you", "your", "please", "hi", "hello", "there"
    };

    public string ProviderName => "Development mock";
    public bool IsDevelopmentMock => true;
    public string ChatModel => "mock-extractive";
    public string EmbeddingModel => "mock-lexical-1536";
    public int EmbeddingDimensions => Dimensions;

    /// <summary>Lexical cosine scores are lower than real embedding scores for the same relevance.</summary>
    public double? RelevanceThresholdOverride => 0.12;

    public Task<AiChatResult> CompleteAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var prompt = request.Messages.LastOrDefault(m => m.Role == AiRole.User)?.Content ?? string.Empty;
        var answer = Answer(prompt);
        var promptTokens = request.Messages.Sum(m => TokenEstimator.Estimate(m.Content));
        return Task.FromResult(new AiChatResult(answer, ChatModel, promptTokens, TokenEstimator.Estimate(answer)));
    }

    public async IAsyncEnumerable<AiStreamEvent> StreamAsync(AiChatRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var result = await CompleteAsync(request, ct);
        foreach (var word in WordSplitRegex().Split(result.Content).Where(w => w.Length > 0))
        {
            await Task.Delay(12, ct); // lets the UI show streaming during development
            yield return new AiStreamDelta(word);
        }
        yield return new AiStreamCompleted(result);
    }

    public Task<AiEmbeddingResult> EmbedAsync(IReadOnlyList<string> inputs, CancellationToken ct = default)
    {
        var vectors = inputs.Select(Embed).ToList();
        return Task.FromResult(new AiEmbeddingResult(vectors, EmbeddingModel, inputs.Sum(TokenEstimator.Estimate)));
    }

    internal static float[] Embed(string text)
    {
        var vector = new float[Dimensions];
        var tokens = Tokens(text).ToList();
        for (var i = 0; i < tokens.Count; i++)
        {
            Add(vector, tokens[i], 1f);
            if (i + 1 < tokens.Count) Add(vector, tokens[i] + " " + tokens[i + 1], 0.5f);
        }
        return VectorMath.Normalize(vector);
    }

    /// <summary>Picks the source sentences that share the most words with the question.</summary>
    private static string Answer(string prompt)
    {
        var question = QuestionRegex().Match(prompt) is { Success: true } q ? q.Groups[1].Value : prompt;
        var questionTokens = Tokens(question).ToHashSet();
        var sources = SourceRegex().Matches(prompt)
            .Select(m => (Number: int.Parse(m.Groups["id"].Value), Text: m.Groups["body"].Value))
            .ToList();
        if (sources.Count == 0 || questionTokens.Count == 0) return "NO_ANSWER";

        var scored = sources
            .SelectMany(s => SentenceRegex().Split(s.Text.ReplaceLineEndings(" "))
                .Select(sentence => sentence.Trim())
                .Where(sentence => sentence.Length > 20)
                .Select((sentence, index) => (s.Number, Sentence: sentence, Index: index,
                    Score: Tokens(sentence).Distinct().Count(questionTokens.Contains))))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Number).ThenBy(x => x.Index)
            .Take(3)
            .OrderBy(x => x.Number).ThenBy(x => x.Index)
            .ToList();
        if (scored.Count == 0) return "NO_ANSWER";

        var sb = new StringBuilder(Label).Append(' ');
        foreach (var (number, sentence, _, _) in scored)
            sb.Append(sentence.TrimEnd()).Append(sentence.EndsWith('.') ? "" : ".").Append(" [").Append(number).Append("] ");
        return sb.ToString().Trim();
    }

    private static IEnumerable<string> Tokens(string text) =>
        WordRegex().Matches(text.ToLowerInvariant())
            .Select(m => m.Value)
            .Where(w => w.Length > 1 && !StopWords.Contains(w))
            .Select(Stem);

    private static string Stem(string word)
    {
        if (word.Length > 5 && word.EndsWith("ing", StringComparison.Ordinal)) return word[..^3];
        if (word.Length > 4 && word.EndsWith("ed", StringComparison.Ordinal)) return word[..^2];
        if (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal)) return word[..^1];
        return word;
    }

    private static void Add(float[] vector, string feature, float weight)
    {
        // FNV-1a: stable across processes (string.GetHashCode is randomised per process).
        var hash = 2166136261u;
        foreach (var c in feature) { hash ^= c; hash *= 16777619u; }
        vector[hash % Dimensions] += (hash & 0x80000000) == 0 ? weight : -weight;
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+")]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"(\s+)")]
    private static partial Regex WordSplitRegex();

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceRegex();

    [GeneratedRegex(@"<source id=""(?<id>\d+)""[^>]*>(?<body>.*?)</source>", RegexOptions.Singleline)]
    private static partial Regex SourceRegex();

    [GeneratedRegex(@"Customer question:\s*(.+)$", RegexOptions.Singleline)]
    private static partial Regex QuestionRegex();
}
