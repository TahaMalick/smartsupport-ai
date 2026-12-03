using System.Net;
using System.Net.Http.Headers;
using System.Text;
using SmartSupport.Application.Features.Assistant;
using SmartSupport.Application.Features.Conversations;
using SmartSupport.Application.Features.Knowledge;
using SmartSupport.Domain.Enums;
using SmartSupport.Infrastructure.Ai;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;
using SmartSupport.Tests.Infrastructure;

namespace SmartSupport.Tests.Integration;

/// <summary>
/// Knowledge base, retrieval-augmented answers, the chat assistant and handoff, through the HTTP API.
/// Uses the offline development AI provider (lexical embeddings, extractive answers) and the in-database
/// vector store, so the full pipeline runs without network access.
/// </summary>
public sealed class KnowledgeAssistantTests(SmartSupportApiFactory factory) : IClassFixture<SmartSupportApiFactory>
{
    private sealed record Org(TestUser Admin, TestUser Agent, TestUser Customer, string Slug);

    private const string RefundArticle = """
        ## Refund policy
        Customers can request a full refund within 14 days of their first payment. Refunds are returned to the
        original payment method within 5 to 10 business days.

        ## Changing plans
        Upgrades take effect immediately and are prorated across the billing month.
        """;

    private async Task<Org> CreateOrgAsync()
    {
        var admin = await factory.RegisterOrganizationAsync();
        var agent = await factory.InviteAndAcceptAsync(admin, Roles.SupportAgent);
        var slug = admin.Auth.User.OrganizationSlug!;
        return new Org(admin, agent, await factory.RegisterCustomerAsync(slug), slug);
    }

    private static async Task<KnowledgeDocumentDto> CreateArticleAsync(TestUser admin, string title, string content,
        DocumentVisibility visibility = DocumentVisibility.Public) =>
        await (await admin.Client.PostJsonAsync("/api/knowledge/articles", new CreateArticleRequest(title, content, visibility, null)))
            .ReadDataAsync<KnowledgeDocumentDto>();

    private static async Task<AssistantAnswer> AskAsync(TestUser user, string question) =>
        await (await user.Client.PostJsonAsync("/api/ai/ask", new AskRequest(question))).ReadDataAsync<AssistantAnswer>();

    private static async Task<ConversationDetailDto> StartChatAsync(TestUser customer, string message) =>
        await (await customer.Client.PostJsonAsync("/api/conversations", new StartConversationRequest(message, null)))
            .ReadDataAsync<ConversationDetailDto>();

    // ---------------------------------------------------------------- knowledge base

    [Fact]
    public async Task An_article_is_chunked_and_indexed_and_its_chunks_can_be_inspected()
    {
        var org = await CreateOrgAsync();
        var document = await CreateArticleAsync(org.Admin, "Billing FAQ", RefundArticle);

        Assert.Equal(DocumentStatus.Indexed, document.Status);
        Assert.True(document.ChunkCount >= 2); // one per heading
        var detail = await (await org.Agent.Client.GetAsync($"/api/knowledge/documents/{document.Id}"))
            .ReadDataAsync<KnowledgeDocumentDetailDto>();
        Assert.Contains(detail.Chunks, c => c.Heading == "Refund policy" && c.Content.Contains("14 days"));
    }

    [Fact]
    public async Task Uploaded_text_files_are_indexed_and_unsupported_or_duplicate_files_are_rejected()
    {
        var org = await CreateOrgAsync();
        var text = "Our office is open Monday to Friday from 9 am to 5 pm Central European Time.";

        var uploaded = await (await org.Admin.Client.PostAsync("/api/knowledge/documents", Upload("hours.txt", text)))
            .ReadDataAsync<KnowledgeDocumentDto>();
        Assert.Equal(DocumentStatus.Indexed, uploaded.Status);
        Assert.Equal("hours", uploaded.Title);

        var duplicate = await org.Admin.Client.PostAsync("/api/knowledge/documents", Upload("copy.txt", text));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        var image = await org.Admin.Client.PostAsync("/api/knowledge/documents",
            Upload("logo.png", "\u0089PNG\r\n\u001a\n0000", "image/png"));
        Assert.Equal(HttpStatusCode.BadRequest, image.StatusCode);
    }

    [Fact]
    public async Task Only_admins_change_the_knowledge_base_and_customers_cannot_browse_it()
    {
        var org = await CreateOrgAsync();

        var byAgent = await org.Agent.Client.PostJsonAsync("/api/knowledge/articles",
            new CreateArticleRequest("Agent article", "Text", DocumentVisibility.Public, null));
        Assert.Equal(HttpStatusCode.Forbidden, byAgent.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await org.Customer.Client.GetAsync("/api/knowledge/documents")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await org.Agent.Client.GetAsync("/api/knowledge/documents")).StatusCode);
    }

    // ---------------------------------------------------------------- answers

    [Fact]
    public async Task Answers_are_grounded_on_the_knowledge_base_with_citations()
    {
        var org = await CreateOrgAsync();
        var document = await CreateArticleAsync(org.Admin, "Billing FAQ", RefundArticle);

        var answer = await AskAsync(org.Customer, "How many days do I have to request a refund?");

        Assert.True(answer.Answered);
        Assert.True(answer.IsDevelopmentMock);
        Assert.StartsWith(DevelopmentMockAiClient.Label, answer.Answer);
        Assert.Contains("14 days", answer.Answer);
        Assert.Contains(answer.Citations, c => c.DocumentId == document.Id);
    }

    [Fact]
    public async Task Questions_outside_the_knowledge_base_are_not_answered()
    {
        var org = await CreateOrgAsync();
        await CreateArticleAsync(org.Admin, "Billing FAQ", RefundArticle);

        var answer = await AskAsync(org.Customer, "Which volcano erupted in Iceland?");

        Assert.False(answer.Answered);
        Assert.Empty(answer.Citations);
    }

    [Fact]
    public async Task Internal_documents_are_used_for_staff_but_never_for_customers()
    {
        var org = await CreateOrgAsync();
        await CreateArticleAsync(org.Admin, "Escalation runbook",
            "Agents may grant a goodwill voucher of 20 euros for delayed parcels without manager approval.",
            DocumentVisibility.Internal);

        var staff = await AskAsync(org.Agent, "Can agents grant a goodwill voucher for delayed parcels?");
        var customer = await AskAsync(org.Customer, "Can agents grant a goodwill voucher for delayed parcels?");

        Assert.True(staff.Answered);
        Assert.False(customer.Answered);

        var help = await (await org.Customer.Client.GetAsync("/api/help-center/articles"))
            .ReadDataAsync<PagedResult<HelpArticleSummaryDto>>();
        Assert.DoesNotContain(help.Items, a => a.Title == "Escalation runbook");
    }

    [Fact]
    public async Task One_organizations_knowledge_never_answers_another_organizations_questions()
    {
        var acme = await CreateOrgAsync();
        var globex = await CreateOrgAsync();
        var secret = await CreateArticleAsync(globex.Admin, "Warehouse codes",
            "The Rotterdam warehouse door code is changed every Monday by the logistics team.");

        var answer = await AskAsync(acme.Customer, "What is the Rotterdam warehouse door code?");
        Assert.False(answer.Answered);
        Assert.DoesNotContain(answer.Citations, c => c.DocumentId == secret.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await acme.Admin.Client.GetAsync($"/api/knowledge/documents/{secret.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await acme.Customer.Client.GetAsync($"/api/help-center/articles/{secret.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await acme.Admin.Client.DeleteAsync($"/api/knowledge/documents/{secret.Id}")).StatusCode);
    }

    [Fact]
    public async Task Deleted_documents_are_no_longer_used()
    {
        var org = await CreateOrgAsync();
        var document = await CreateArticleAsync(org.Admin, "Billing FAQ", RefundArticle);
        Assert.True((await AskAsync(org.Customer, "How long do refunds take?")).Answered);

        await (await org.Admin.Client.DeleteAsync($"/api/knowledge/documents/{document.Id}")).ReadApiAsync();

        Assert.False((await AskAsync(org.Customer, "How long do refunds take?")).Answered);
        Assert.Equal(HttpStatusCode.NotFound, (await org.Customer.Client.GetAsync($"/api/help-center/articles/{document.Id}")).StatusCode);
    }

    [Fact]
    public async Task Answers_can_be_streamed_as_server_sent_events()
    {
        var org = await CreateOrgAsync();
        await CreateArticleAsync(org.Admin, "Billing FAQ", RefundArticle);

        var response = await org.Customer.Client.PostJsonAsync("/api/ai/ask/stream", new AskRequest("How do I request a refund?"));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("event: sources", body);
        Assert.Contains("event: delta", body);
        Assert.Contains("event: done", body);
    }

    // ---------------------------------------------------------------- chat assistant

    [Fact]
    public async Task The_assistant_answers_chats_from_the_knowledge_base_and_customers_can_rate_answers()
    {
        var org = await CreateOrgAsync();
        var document = await CreateArticleAsync(org.Admin, "Billing FAQ", RefundArticle);

        var chat = await StartChatAsync(org.Customer, "How many days do I have to ask for a refund?");

        Assert.Equal(ConversationStatus.Bot, chat.Conversation.Status);
        var reply = Assert.Single(chat.Messages, m => m.Role == ChatMessageRole.Assistant);
        Assert.Contains("14 days", reply.Content);
        Assert.Contains(reply.Citations!, c => c.DocumentId == document.Id);

        var rated = await (await org.Customer.Client.PostJsonAsync(
                $"/api/conversations/{chat.Conversation.Id}/messages/{reply.Id}/feedback", new MessageFeedbackRequest(true)))
            .ReadDataAsync<ChatMessageDto>();
        Assert.Equal((short)1, rated.Feedback);

        // Assistant chats are not in the agents' open queue until they're handed off.
        var open = await (await org.Agent.Client.GetAsync("/api/conversations")).ReadDataAsync<PagedResult<ConversationSummaryDto>>();
        Assert.DoesNotContain(open.Items, c => c.Id == chat.Conversation.Id);
        var bot = await (await org.Agent.Client.GetAsync("/api/conversations?view=bot")).ReadDataAsync<PagedResult<ConversationSummaryDto>>();
        Assert.Contains(bot.Items, c => c.Id == chat.Conversation.Id);
    }

    [Fact]
    public async Task The_assistant_hands_off_when_it_cannot_answer()
    {
        var org = await CreateOrgAsync();
        await CreateArticleAsync(org.Admin, "Billing FAQ", RefundArticle);

        var chat = await StartChatAsync(org.Customer, "My server in Sydney keeps rebooting every night");

        Assert.Equal(ConversationStatus.WaitingForAgent, chat.Conversation.Status);
        Assert.DoesNotContain(chat.Messages, m => m.Role == ChatMessageRole.Assistant);
        Assert.Contains(chat.Messages, m => m.Role == ChatMessageRole.System && m.Content.Contains("member of our team"));
        var waiting = await (await org.Agent.Client.GetAsync("/api/conversations?view=waiting")).ReadDataAsync<PagedResult<ConversationSummaryDto>>();
        Assert.Contains(waiting.Items, c => c.Id == chat.Conversation.Id);
    }

    [Fact]
    public async Task Customers_can_ask_for_a_person_at_any_time()
    {
        var org = await CreateOrgAsync();
        await CreateArticleAsync(org.Admin, "Billing FAQ", RefundArticle);
        var chat = await StartChatAsync(org.Customer, "How long do refunds take?");
        Assert.Equal(ConversationStatus.Bot, chat.Conversation.Status);

        await (await org.Customer.Client.PostJsonAsync($"/api/conversations/{chat.Conversation.Id}/messages",
            new SendChatMessageRequest("I want to talk to a human please"))).ReadDataAsync<ChatMessageDto>();

        var detail = await (await org.Customer.Client.GetAsync($"/api/conversations/{chat.Conversation.Id}"))
            .ReadDataAsync<ConversationDetailDto>();
        Assert.Equal(ConversationStatus.WaitingForAgent, detail.Conversation.Status);
    }

    [Fact]
    public async Task Agents_get_reply_suggestions_grounded_on_internal_knowledge()
    {
        var org = await CreateOrgAsync();
        await CreateArticleAsync(org.Admin, "Escalation runbook",
            "Agents may grant a goodwill voucher of 20 euros for delayed parcels without manager approval.",
            DocumentVisibility.Internal);
        var chat = await StartChatAsync(org.Customer, "My parcel is delayed, can I get a goodwill voucher?");
        Assert.Equal(ConversationStatus.WaitingForAgent, chat.Conversation.Status); // internal docs never answer customers

        var suggestion = await (await org.Agent.Client.PostAsync($"/api/conversations/{chat.Conversation.Id}/suggest-reply", null))
            .ReadDataAsync<SuggestedReplyDto>();

        Assert.True(suggestion.Grounded);
        Assert.Contains("20 euros", suggestion.Text);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await org.Customer.Client.PostAsync($"/api/conversations/{chat.Conversation.Id}/suggest-reply", null)).StatusCode);
    }

    [Fact]
    public async Task Ai_usage_is_recorded_per_organization_and_visible_to_admins_only()
    {
        var org = await CreateOrgAsync();
        await CreateArticleAsync(org.Admin, "Billing FAQ", RefundArticle);
        await AskAsync(org.Customer, "How long do refunds take?");

        var usage = await (await org.Admin.Client.GetAsync("/api/ai/usage")).ReadDataAsync<AiUsageSummaryDto>();
        Assert.True(usage.TokensUsed > 0);
        Assert.Contains(usage.ByOperation, o => o.Operation == AiOperation.Embedding);
        Assert.Contains(usage.ByOperation, o => o.Operation == AiOperation.Chat);
        Assert.Equal(0m, usage.EstimatedCostUsd); // development mock
        Assert.True(usage.IsDevelopmentMock);

        var other = await CreateOrgAsync();
        var otherUsage = await (await other.Admin.Client.GetAsync("/api/ai/usage")).ReadDataAsync<AiUsageSummaryDto>();
        Assert.Equal(0, otherUsage.TokensUsed);
        Assert.Equal(HttpStatusCode.Forbidden, (await org.Agent.Client.GetAsync("/api/ai/usage")).StatusCode);
    }

    private static MultipartFormDataContent Upload(string fileName, string content, string contentType = "text/plain")
    {
        var file = new ByteArrayContent(Encoding.Latin1.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent
        {
            { file, "file", fileName },
            { new StringContent(DocumentVisibility.Public.ToString()), "visibility" }
        };
    }
}
