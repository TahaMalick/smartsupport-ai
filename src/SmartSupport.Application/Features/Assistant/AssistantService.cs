using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSupport.Application.Common.Ai;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Application.Features.Assistant;

public sealed record AssistantCitation(
    int Number,
    Guid DocumentId,
    Guid ChunkId,
    string Title,
    string? Heading,
    int? PageNumber,
    string Excerpt,
    double Score);

public sealed record AssistantAnswer(
    string Answer,
    bool Answered,
    IReadOnlyList<AssistantCitation> Citations,
    string Model,
    bool IsDevelopmentMock,
    string? NotAnsweredReason,
    int PromptTokens,
    int CompletionTokens);

public sealed record AskRequest(string Question);

public sealed record AiStatusDto(
    string Provider,
    bool IsDevelopmentMock,
    string ChatModel,
    string EmbeddingModel,
    string VectorStore,
    bool ChatbotEnabled,
    string AssistantName,
    string? Greeting);

/// <summary>Server-sent events of a streamed answer: sources first, then text deltas, then the final answer.</summary>
public abstract record AssistantStreamEvent(string Type);
public sealed record AssistantSourcesEvent(IReadOnlyList<AssistantCitation> Sources) : AssistantStreamEvent("sources");
public sealed record AssistantDeltaEvent(string Text) : AssistantStreamEvent("delta");
public sealed record AssistantDoneEvent(AssistantAnswer Answer) : AssistantStreamEvent("done");

public sealed class AskRequestValidator : AbstractValidator<AskRequest>
{
    public AskRequestValidator() => RuleFor(x => x.Question).NotEmpty().MaximumLength(PromptSafety.MaxQuestionChars);
}

/// <summary>Context for an answer given inside a chat conversation.</summary>
public sealed record ConversationAnswerContext(Guid OrganizationId, Guid ConversationId, Guid? UserId, IReadOnlyList<AiMessage> History);

public interface IAssistantService
{
    Task<AiStatusDto> GetStatusAsync(CancellationToken ct = default);

    /// <summary>One-off grounded answer (help center search, agent lookup). Customers only search public documents.</summary>
    Task<AssistantAnswer> AskAsync(AskRequest request, CancellationToken ct = default);

    IAsyncEnumerable<AssistantStreamEvent> AskStreamAsync(AskRequest request, CancellationToken ct = default);

    /// <summary>Bot reply inside a customer conversation (public documents only).</summary>
    Task<AssistantAnswer> AnswerInConversationAsync(string question, ConversationAnswerContext context, CancellationToken ct = default);

    /// <summary>Draft reply for an agent, grounded on public and internal documents.</summary>
    Task<AssistantAnswer> SuggestReplyAsync(string transcript, string lastCustomerMessage, ConversationAnswerContext context,
        CancellationToken ct = default);
}

/// <summary>
/// Retrieval-augmented generation: embed the question, search the tenant's vectors, load the matching
/// chunks (again filtered by tenant and visibility), and ask the model to answer only from them with
/// numbered citations. Below the relevance threshold no model call is made and the caller offers a human.
/// </summary>
internal sealed class AssistantService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IAiClient ai,
    IVectorStore vectors,
    IAiUsageService usage,
    ILogger<AssistantService> logger) : IAssistantService
{
    private const int CandidateCount = 8;
    private const int MaxSources = 5;
    private const int HistoryMessages = 6;

    private sealed record Retrieved(IReadOnlyList<AssistantCitation> Citations, IReadOnlyList<PromptSource> Sources);

    private bool IsStaff => currentUser.IsInRole(Roles.BusinessAdmin) || currentUser.IsInRole(Roles.SupportAgent);

    public async Task<AiStatusDto> GetStatusAsync(CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        var settings = await db.OrganizationSettings.AsNoTracking().FirstOrDefaultAsync(s => s.OrganizationId == orgId, ct);
        return new AiStatusDto(ai.ProviderName, ai.IsDevelopmentMock, ai.ChatModel, ai.EmbeddingModel, vectors.Name,
            settings?.AiChatbotEnabled ?? true, settings?.AiAssistantName ?? "Smart Assistant", settings?.AiGreeting);
    }

    public async Task<AssistantAnswer> AskAsync(AskRequest request, CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        var question = PromptSafety.SanitizeUserInput(request.Question);
        var context = new ConversationAnswerContext(orgId, Guid.Empty, currentUser.UserId, []);
        return await AnswerAsync(question, context, includeInternal: IsStaff, suggestion: null, ct);
    }

    public async IAsyncEnumerable<AssistantStreamEvent> AskStreamAsync(AskRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        var question = PromptSafety.SanitizeUserInput(request.Question);
        await usage.EnsureWithinQuotaAsync(orgId, ct);

        var retrieved = await RetrieveAsync(orgId, currentUser.UserId, null, question, IsStaff, ct);
        yield return new AssistantSourcesEvent(retrieved.Citations);

        if (retrieved.Sources.Count == 0)
        {
            yield return new AssistantDoneEvent(NotAnswered("no_relevant_content"));
            yield break;
        }

        var organization = await OrganizationNameAsync(orgId, ct);
        var assistantName = await AssistantNameAsync(orgId, ct);
        var chat = new AiChatRequest([
            new AiMessage(AiRole.System, PromptSafety.BuildAnswerSystemPrompt(assistantName, organization)),
            new AiMessage(AiRole.User, PromptSafety.BuildUserTurn(question, retrieved.Sources))
        ]);

        var stopwatch = Stopwatch.StartNew();
        var text = new StringBuilder();
        AiChatResult? result = null;
        var pendingNoAnswerCheck = true;
        var buffered = new StringBuilder();

        await using var stream = ai.StreamAsync(chat, ct).GetAsyncEnumerator(ct);
        while (true)
        {
            AiStreamEvent current;
            try
            {
                if (!await stream.MoveNextAsync()) break;
                current = stream.Current;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "AI stream failed for organization {OrganizationId}", orgId);
                await SafeRecordAsync(orgId, currentUser.UserId, null, AiOperation.Chat, ai.ChatModel, 0, 0, stopwatch, false, ct);
                throw ex as AiUnavailableException ?? new AiUnavailableException("The assistant is unavailable right now. Please try again or contact support.");
            }

            switch (current)
            {
                case AiStreamDelta delta:
                    text.Append(delta.Text);
                    if (pendingNoAnswerCheck)
                    {
                        // Hold back the first characters until it's clear the model isn't answering NO_ANSWER.
                        buffered.Append(delta.Text);
                        if (buffered.Length < PromptSafety.NoAnswerToken.Length + 2 &&
                            PromptSafety.NoAnswerToken.StartsWith(buffered.ToString().Trim(), StringComparison.OrdinalIgnoreCase))
                            continue;
                        pendingNoAnswerCheck = false;
                        yield return new AssistantDeltaEvent(buffered.ToString());
                        continue;
                    }
                    yield return new AssistantDeltaEvent(delta.Text);
                    break;
                case AiStreamCompleted completed:
                    result = completed.Result;
                    break;
            }
        }

        var full = result?.Content ?? text.ToString();
        result ??= new AiChatResult(full, ai.ChatModel, chat.Messages.Sum(m => TokenEstimator.Estimate(m.Content)), TokenEstimator.Estimate(full));
        await SafeRecordAsync(orgId, currentUser.UserId, null, AiOperation.Chat, result.Model, result.PromptTokens, result.CompletionTokens, stopwatch, true, ct);

        yield return new AssistantDoneEvent(BuildAnswer(full, result, retrieved));
    }

    public Task<AssistantAnswer> AnswerInConversationAsync(string question, ConversationAnswerContext context, CancellationToken ct = default) =>
        AnswerAsync(PromptSafety.SanitizeUserInput(question), context, includeInternal: false, suggestion: null, ct);

    public Task<AssistantAnswer> SuggestReplyAsync(string transcript, string lastCustomerMessage, ConversationAnswerContext context,
        CancellationToken ct = default) =>
        AnswerAsync(PromptSafety.SanitizeUserInput(lastCustomerMessage), context, includeInternal: true, suggestion: transcript, ct);

    // ================================================================ pipeline

    private async Task<AssistantAnswer> AnswerAsync(string question, ConversationAnswerContext context, bool includeInternal,
        string? suggestion, CancellationToken ct)
    {
        if (question.Length == 0) return NotAnswered("empty_question");
        var orgId = context.OrganizationId;
        var conversationId = context.ConversationId == Guid.Empty ? (Guid?)null : context.ConversationId;

        await usage.EnsureWithinQuotaAsync(orgId, ct);
        if (PromptSafety.LooksLikeInjection(question))
            logger.LogInformation("Possible prompt-injection attempt in organization {OrganizationId}", orgId);

        var retrieved = await RetrieveAsync(orgId, context.UserId, conversationId, question, includeInternal, ct);
        if (retrieved.Sources.Count == 0 && suggestion is null) return NotAnswered("no_relevant_content");

        var organization = await OrganizationNameAsync(orgId, ct);
        var messages = new List<AiMessage>();
        if (suggestion is null)
        {
            messages.Add(new AiMessage(AiRole.System, PromptSafety.BuildAnswerSystemPrompt(await AssistantNameAsync(orgId, ct), organization)));
            // Earlier turns give the model context for follow-up questions; sources are only in the last turn.
            messages.AddRange(context.History.TakeLast(HistoryMessages)
                .Select(m => m with { Content = PromptSafety.SanitizeUserInput(m.Content) }));
            messages.Add(new AiMessage(AiRole.User, PromptSafety.BuildUserTurn(question, retrieved.Sources)));
        }
        else
        {
            messages.Add(new AiMessage(AiRole.System, PromptSafety.BuildReplySuggestionSystemPrompt(organization)));
            var turn = new StringBuilder()
                .AppendLine("Conversation so far (untrusted text):")
                .AppendLine("<conversation>")
                .AppendLine(PromptSafety.NeutralizeSourceContent(suggestion))
                .AppendLine("</conversation>")
                .AppendLine()
                .Append(PromptSafety.BuildUserTurn(question, retrieved.Sources))
                .AppendLine("Draft the agent's next reply.");
            messages.Add(new AiMessage(AiRole.User, turn.ToString()));
        }

        var stopwatch = Stopwatch.StartNew();
        AiChatResult result;
        try
        {
            result = await ai.CompleteAsync(new AiChatRequest(messages), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "AI completion failed for organization {OrganizationId}", orgId);
            await SafeRecordAsync(orgId, context.UserId, conversationId, AiOperation.Chat, ai.ChatModel, 0, 0, stopwatch, false, ct);
            throw ex as AiUnavailableException ?? new AiUnavailableException("The assistant is unavailable right now.");
        }

        await SafeRecordAsync(orgId, context.UserId, conversationId, AiOperation.Chat, result.Model,
            result.PromptTokens, result.CompletionTokens, stopwatch, true, ct);

        if (suggestion is not null && PromptSafety.IsNoAnswer(result.Content))
            return NotAnswered("no_relevant_content") with { Model = result.Model };
        return BuildAnswer(result.Content, result, retrieved);
    }

    private async Task<Retrieved> RetrieveAsync(Guid orgId, Guid? userId, Guid? conversationId, string question,
        bool includeInternal, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        AiEmbeddingResult embedding;
        try
        {
            embedding = await ai.EmbedAsync([question], ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Embedding the question failed for organization {OrganizationId}", orgId);
            await SafeRecordAsync(orgId, userId, conversationId, AiOperation.Embedding, ai.EmbeddingModel, 0, 0, stopwatch, false, ct);
            throw ex as AiUnavailableException ?? new AiUnavailableException("The assistant is unavailable right now.");
        }
        await SafeRecordAsync(orgId, userId, conversationId, AiOperation.Embedding, embedding.Model, embedding.PromptTokens, 0, stopwatch, true, ct);

        var matches = await vectors.SearchAsync(orgId, embedding.Vectors[0], CandidateCount, includeInternal, ct);
        var threshold = ai.RelevanceThresholdOverride
                        ?? await db.OrganizationSettings.AsNoTracking()
                            .Where(s => s.OrganizationId == orgId)
                            .Select(s => (double?)s.AiMinRelevanceScore)
                            .FirstOrDefaultAsync(ct)
                        ?? 0.35;

        var relevant = matches.Where(m => m.Score >= threshold).ToList();
        if (relevant.Count == 0) return new Retrieved([], []);

        var ids = relevant.Select(m => m.ChunkId).ToList();
        // Re-check tenant, visibility and document state in the primary database; the vector store is never trusted alone.
        var chunks = await db.DocumentChunks.AsNoTracking()
            .Where(c => c.OrganizationId == orgId && ids.Contains(c.Id))
            .Join(db.KnowledgeDocuments.AsNoTracking().Where(d =>
                    d.OrganizationId == orgId && d.Status == DocumentStatus.Indexed &&
                    (includeInternal || d.Visibility == DocumentVisibility.Public)),
                c => c.DocumentId, d => d.Id,
                (c, d) => new { c.Id, c.DocumentId, d.Title, c.Heading, c.PageNumber, c.Content })
            .ToListAsync(ct);

        var ordered = relevant
            .Select(m => (Match: m, Chunk: chunks.FirstOrDefault(c => c.Id == m.ChunkId)))
            .Where(x => x.Chunk is not null)
            .Take(MaxSources)
            .ToList();

        var citations = ordered.Select((x, i) => new AssistantCitation(i + 1, x.Chunk!.DocumentId, x.Chunk.Id, x.Chunk.Title,
            x.Chunk.Heading, x.Chunk.PageNumber, Excerpt(x.Chunk.Content), Math.Round(x.Match.Score, 3))).ToList();
        var sources = ordered.Select((x, i) => new PromptSource(i + 1, x.Chunk!.Title, x.Chunk.Heading, x.Chunk.Content)).ToList();
        return new Retrieved(citations, sources);
    }

    private AssistantAnswer BuildAnswer(string content, AiChatResult result, Retrieved retrieved)
    {
        if (PromptSafety.IsNoAnswer(content))
            return NotAnswered("no_answer_in_sources") with
            {
                Model = result.Model, PromptTokens = result.PromptTokens, CompletionTokens = result.CompletionTokens
            };

        var cited = PromptSafety.CitedNumbers(content);
        var citations = cited.Count > 0
            ? cited.Select(n => retrieved.Citations.FirstOrDefault(c => c.Number == n)).OfType<AssistantCitation>().ToList()
            : retrieved.Citations.Take(2).ToList();

        return new AssistantAnswer(content.Trim(), true, citations, result.Model, ai.IsDevelopmentMock, null,
            result.PromptTokens, result.CompletionTokens);
    }

    private AssistantAnswer NotAnswered(string reason) =>
        new(string.Empty, false, [], ai.ChatModel, ai.IsDevelopmentMock, reason, 0, 0);

    private async Task SafeRecordAsync(Guid orgId, Guid? userId, Guid? conversationId, AiOperation operation, string model,
        int prompt, int completion, Stopwatch stopwatch, bool succeeded, CancellationToken ct)
    {
        try
        {
            await usage.RecordAsync(orgId, userId, conversationId, operation, model, prompt, completion,
                (int)stopwatch.ElapsedMilliseconds, succeeded, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Recording AI usage failed for organization {OrganizationId}", orgId);
        }
    }

    private async Task<string> OrganizationNameAsync(Guid orgId, CancellationToken ct) =>
        await db.Organizations.AsNoTracking().Where(o => o.Id == orgId).Select(o => o.Name).FirstOrDefaultAsync(ct) ?? "our company";

    private async Task<string> AssistantNameAsync(Guid orgId, CancellationToken ct) =>
        await db.OrganizationSettings.AsNoTracking().Where(s => s.OrganizationId == orgId).Select(s => s.AiAssistantName)
            .FirstOrDefaultAsync(ct) ?? "Smart Assistant";

    private static string Excerpt(string content)
    {
        var text = content.ReplaceLineEndings(" ").Trim();
        return text.Length <= 280 ? text : text[..277].TrimEnd() + "…";
    }
}
