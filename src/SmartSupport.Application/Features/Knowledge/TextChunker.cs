using System.Text;
using System.Text.RegularExpressions;
using SmartSupport.Application.Common.Ai;

namespace SmartSupport.Application.Features.Knowledge;

public sealed record ChunkDraft(string Content, string? Heading, int? PageNumber, int TokenCount);

/// <summary>
/// Splits extracted text into retrieval-sized chunks. Paragraphs are kept whole where possible,
/// Markdown headings become each chunk's heading, long paragraphs are split on sentence boundaries,
/// and consecutive chunks overlap slightly so an answer spanning a boundary is still found.
/// </summary>
public static partial class TextChunker
{
    public const int DefaultTargetTokens = 350;
    public const int DefaultOverlapTokens = 50;
    public const int MaxChunksPerDocument = 2_000;

    public static IReadOnlyList<ChunkDraft> Chunk(IReadOnlyList<ExtractedSection> sections,
        int targetTokens = DefaultTargetTokens, int overlapTokens = DefaultOverlapTokens)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(targetTokens, 50);
        overlapTokens = Math.Clamp(overlapTokens, 0, targetTokens / 2);

        var chunks = new List<ChunkDraft>();
        var buffer = new StringBuilder();
        var hasNewContent = false; // false while the buffer only holds the overlap carried from the previous chunk
        string? bufferHeading = null;
        int? bufferPage = null;

        void Flush(bool keepOverlap)
        {
            var text = buffer.ToString().Trim();
            buffer.Clear();
            if (!hasNewContent || text.Length == 0) return;

            if (chunks.Count < MaxChunksPerDocument)
                chunks.Add(new ChunkDraft(text, bufferHeading, bufferPage, TokenEstimator.Estimate(text)));
            hasNewContent = false;

            if (keepOverlap && overlapTokens > 0)
                buffer.Append(Tail(text, overlapTokens * 4)).Append("\n\n");
        }

        foreach (var section in sections)
        {
            var heading = Clean(section.Heading);
            foreach (var paragraph in Paragraphs(section.Text))
            {
                if (HeadingRegex().Match(paragraph) is { Success: true } h)
                {
                    // A new heading starts a new chunk so each chunk has one topic.
                    Flush(keepOverlap: false);
                    heading = Clean(h.Groups["text"].Value);
                    continue;
                }

                if (!string.Equals(bufferHeading, heading, StringComparison.Ordinal) || bufferPage != section.PageNumber)
                {
                    Flush(keepOverlap: false);
                    bufferHeading = heading;
                    bufferPage = section.PageNumber;
                }

                foreach (var piece in SplitLong(paragraph, targetTokens))
                {
                    if (hasNewContent && TokenEstimator.Estimate(buffer.ToString()) + TokenEstimator.Estimate(piece) > targetTokens)
                        Flush(keepOverlap: true);
                    buffer.Append(piece).Append("\n\n");
                    hasNewContent = true;
                }
            }
        }

        Flush(keepOverlap: false);
        return chunks;
    }

    /// <summary>Collapses whitespace inside paragraphs and drops empty ones.</summary>
    private static IEnumerable<string> Paragraphs(string text) =>
        ParagraphBreakRegex().Split(HeadingLineRegex().Replace(text.Replace("\r\n", "\n").Replace('\r', '\n'), "\n\n$1\n\n"))
            .Select(p => SpacesRegex().Replace(p, " ").Trim())
            .Where(p => p.Length > 0);

    private static IEnumerable<string> SplitLong(string paragraph, int targetTokens)
    {
        if (TokenEstimator.Estimate(paragraph) <= targetTokens)
        {
            yield return paragraph;
            yield break;
        }

        var current = new StringBuilder();
        foreach (var sentence in SentenceRegex().Split(paragraph).Where(s => s.Length > 0))
        {
            if (current.Length > 0 && TokenEstimator.Estimate(current.ToString()) + TokenEstimator.Estimate(sentence) > targetTokens)
            {
                yield return current.ToString().Trim();
                current.Clear();
            }

            // A single sentence longer than the target (tables, run-on text) is hard-split on spaces.
            if (TokenEstimator.Estimate(sentence) > targetTokens)
            {
                foreach (var part in HardSplit(sentence, targetTokens * 4)) yield return part;
                continue;
            }
            current.Append(sentence).Append(' ');
        }

        if (current.Length > 0) yield return current.ToString().Trim();
    }

    private static IEnumerable<string> HardSplit(string text, int maxChars)
    {
        var start = 0;
        while (start < text.Length)
        {
            var length = Math.Min(maxChars, text.Length - start);
            if (start + length < text.Length)
            {
                var space = text.LastIndexOf(' ', start + length - 1, length);
                if (space > start) length = space - start;
            }
            yield return text.Substring(start, length).Trim();
            start += length;
        }
    }

    private static string Tail(string text, int maxChars)
    {
        if (text.Length <= maxChars) return text;
        var start = text.Length - maxChars;
        var space = text.IndexOf(' ', start);
        return space < 0 ? text[start..] : text[(space + 1)..];
    }

    private static string? Clean(string? heading)
    {
        if (string.IsNullOrWhiteSpace(heading)) return null;
        var h = SpacesRegex().Replace(heading, " ").Trim().TrimEnd(':');
        return h.Length > 256 ? h[..256] : h;
    }

    [GeneratedRegex(@"^#{1,6}\s+(?<text>.+)$")]
    private static partial Regex HeadingRegex();

    /// <summary>Markdown heading lines become paragraphs of their own, even without blank lines around them.</summary>
    [GeneratedRegex(@"(?m)^(#{1,6}[ \t]+\S.*)$")]
    private static partial Regex HeadingLineRegex();

    [GeneratedRegex(@"\n\s*\n")]
    private static partial Regex ParagraphBreakRegex();

    [GeneratedRegex(@"[ \t\n]+")]
    private static partial Regex SpacesRegex();

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceRegex();
}
