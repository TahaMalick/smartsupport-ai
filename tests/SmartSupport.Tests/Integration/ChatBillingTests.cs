using System.Net;
using SmartSupport.Application.Features.Analytics;
using SmartSupport.Application.Features.Billing;
using SmartSupport.Application.Features.Conversations;
using SmartSupport.Application.Features.Platform;
using SmartSupport.Application.Features.Tickets;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;
using SmartSupport.Tests.Infrastructure;

namespace SmartSupport.Tests.Integration;

/// <summary>Live chat, team performance and billing through the HTTP API.</summary>
public sealed class ChatBillingTests(SmartSupportApiFactory factory) : IClassFixture<SmartSupportApiFactory>
{
    private sealed record Org(TestUser Admin, TestUser Agent, TestUser Customer, string Slug);

    private async Task<Org> CreateOrgAsync()
    {
        var admin = await factory.RegisterOrganizationAsync();
        var agent = await factory.InviteAndAcceptAsync(admin, Roles.SupportAgent);
        var slug = admin.Auth.User.OrganizationSlug!;
        return new Org(admin, agent, await factory.RegisterCustomerAsync(slug), slug);
    }

    private static async Task<ConversationDetailDto> StartChatAsync(TestUser customer, string message) =>
        await (await customer.Client.PostJsonAsync("/api/conversations", new StartConversationRequest(message, null)))
            .ReadDataAsync<ConversationDetailDto>();

    // ---------------------------------------------------------------- chat

    [Fact]
    public async Task Customer_chat_waits_for_an_agent_and_the_first_agent_reply_takes_it()
    {
        var org = await CreateOrgAsync();
        var chat = await StartChatAsync(org.Customer, "Is anyone there?");
        Assert.Equal(ConversationStatus.WaitingForAgent, chat.Conversation.Status);

        var waiting = await (await org.Agent.Client.GetAsync("/api/conversations?view=waiting"))
            .ReadDataAsync<PagedResult<ConversationSummaryDto>>();
        Assert.Contains(waiting.Items, c => c.Id == chat.Conversation.Id);

        var reply = await (await org.Agent.Client.PostJsonAsync($"/api/conversations/{chat.Conversation.Id}/messages",
            new SendChatMessageRequest("Hi! How can I help?"))).ReadDataAsync<ChatMessageDto>();
        Assert.Equal(ChatMessageRole.Agent, reply.Role);

        var detail = await (await org.Customer.Client.GetAsync($"/api/conversations/{chat.Conversation.Id}"))
            .ReadDataAsync<ConversationDetailDto>();
        Assert.Equal(ConversationStatus.WithAgent, detail.Conversation.Status);
        Assert.Equal(org.Agent.UserId, detail.Conversation.AssignedAgent?.Id);
        Assert.Equal(2, detail.Conversation.MessageCount);
    }

    [Fact]
    public async Task Chats_are_private_to_their_customer_and_their_organization()
    {
        var acme = await CreateOrgAsync();
        var globex = await CreateOrgAsync();
        var otherCustomer = await factory.RegisterCustomerAsync(acme.Slug);
        var chat = await StartChatAsync(acme.Customer, "Private question");
        var id = chat.Conversation.Id;

        Assert.Equal(HttpStatusCode.NotFound, (await otherCustomer.Client.GetAsync($"/api/conversations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await globex.Agent.Client.GetAsync($"/api/conversations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await globex.Agent.Client.PostJsonAsync($"/api/conversations/{id}/messages",
            new SendChatMessageRequest("hello"))).StatusCode);

        var globexInbox = await (await globex.Admin.Client.GetAsync("/api/conversations?view=all"))
            .ReadDataAsync<PagedResult<ConversationSummaryDto>>();
        Assert.DoesNotContain(globexInbox.Items, c => c.Id == id);
    }

    [Fact]
    public async Task Customers_cannot_claim_and_agents_cannot_start_chats()
    {
        var org = await CreateOrgAsync();
        var chat = await StartChatAsync(org.Customer, "Help");

        Assert.Equal(HttpStatusCode.Forbidden, (await org.Customer.Client.PostAsync($"/api/conversations/{chat.Conversation.Id}/claim", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await org.Agent.Client.PostJsonAsync("/api/conversations",
            new StartConversationRequest("Agents don't start chats", null))).StatusCode);
    }

    [Fact]
    public async Task Closed_chats_reject_new_messages()
    {
        var org = await CreateOrgAsync();
        var chat = await StartChatAsync(org.Customer, "Quick one");
        var closed = await (await org.Customer.Client.PostAsync($"/api/conversations/{chat.Conversation.Id}/close", null))
            .ReadDataAsync<ConversationDetailDto>();
        Assert.Equal(ConversationStatus.Closed, closed.Conversation.Status);

        var late = await org.Customer.Client.PostJsonAsync($"/api/conversations/{chat.Conversation.Id}/messages", new SendChatMessageRequest("one more thing"));
        Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);
    }

    [Fact]
    public async Task A_chat_can_be_converted_into_a_ticket_with_its_transcript_once()
    {
        var org = await CreateOrgAsync();
        var chat = await StartChatAsync(org.Customer, "My export keeps failing at 99%");
        var id = chat.Conversation.Id;
        await (await org.Agent.Client.PostAsync($"/api/conversations/{id}/claim", null)).ReadDataAsync<ConversationDetailDto>();

        var ticket = await (await org.Agent.Client.PostJsonAsync($"/api/conversations/{id}/convert-to-ticket",
            new ConvertToTicketRequest("Export fails at 99%", TicketPriority.High, null))).ReadDataAsync<TicketDetailDto>();

        Assert.Equal(org.Customer.UserId, ticket.Ticket.Customer.Id);
        Assert.Equal(TicketChannel.Chat, ticket.Ticket.Channel);
        Assert.Equal(TicketPriority.High, ticket.Ticket.Priority);
        Assert.Contains("My export keeps failing at 99%", ticket.Description);

        var conversation = await (await org.Agent.Client.GetAsync($"/api/conversations/{id}")).ReadDataAsync<ConversationDetailDto>();
        Assert.Equal(ticket.Ticket.Id, conversation.Conversation.TicketId);

        var again = await org.Agent.Client.PostJsonAsync($"/api/conversations/{id}/convert-to-ticket", new ConvertToTicketRequest(null, null, null));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    // ---------------------------------------------------------------- team performance

    [Fact]
    public async Task Team_performance_lists_each_staff_member_with_real_figures()
    {
        var org = await CreateOrgAsync();
        var created = await (await org.Customer.Client.PostAsync("/api/tickets", new MultipartFormDataContent
        {
            { new StringContent("Help me"), "subject" },
            { new StringContent("Something is broken"), "description" }
        })).ReadDataAsync<TicketDetailDto>();
        var replyForm = new MultipartFormDataContent { { new StringContent("Looking into it"), "body" } };
        await (await org.Agent.Client.PostAsync($"/api/tickets/{created.Ticket.Id}/messages", replyForm)).ReadDataAsync<TicketDetailDto>();

        var team = await (await org.Admin.Client.GetAsync("/api/analytics/team?days=30")).ReadDataAsync<TeamPerformanceDto>();

        Assert.Equal(2, team.Agents.Count); // admin + agent
        var agent = team.Agents.Single(a => a.AgentId == org.Agent.UserId);
        Assert.Equal(1, agent.ActiveTickets);
        Assert.NotNull(agent.AvgFirstResponseMinutes);
        Assert.Equal(HttpStatusCode.Forbidden, (await org.Customer.Client.GetAsync("/api/analytics/team")).StatusCode);
    }

    // ---------------------------------------------------------------- billing

    [Fact]
    public async Task Subscription_shows_plan_and_real_usage()
    {
        var org = await CreateOrgAsync();
        var sub = await (await org.Admin.Client.GetAsync("/api/billing/subscription")).ReadDataAsync<SubscriptionDetailDto>();

        Assert.Equal(PlanTier.Free, sub.Plan.Tier);
        Assert.Equal("Mock", sub.PaymentProvider);
        var seats = sub.Usage.Single(u => u.Key == "agents");
        Assert.Equal(2, seats.Used);
        Assert.Equal(2, seats.Limit);
    }

    [Fact]
    public async Task Upgrading_creates_a_paid_invoice_and_downgrading_below_usage_is_refused()
    {
        var org = await CreateOrgAsync();
        var plans = await (await factory.CreateClient().GetAsync("/api/public/plans")).ReadDataAsync<List<PlanDto>>();
        var starter = plans.Single(p => p.Tier == PlanTier.Starter);
        var free = plans.Single(p => p.Tier == PlanTier.Free);

        var upgraded = await (await org.Admin.Client.PostJsonAsync("/api/billing/change-plan", new ChangePlanRequest(starter.Id)))
            .ReadDataAsync<SubscriptionDetailDto>();
        Assert.Equal(PlanTier.Starter, upgraded.Plan.Tier);

        var invoices = await (await org.Admin.Client.GetAsync("/api/billing/invoices")).ReadDataAsync<PagedResult<InvoiceDto>>();
        var invoice = Assert.Single(invoices.Items);
        Assert.Equal(starter.MonthlyPrice, invoice.Amount);
        Assert.Equal(BillingStatus.Paid, invoice.Status);

        // Fill a third seat (Starter allows 5), then try to go back to Free (2 seats).
        await factory.InviteAndAcceptAsync(org.Admin, Roles.SupportAgent);
        var downgrade = await org.Admin.Client.PostJsonAsync("/api/billing/change-plan", new ChangePlanRequest(free.Id));
        Assert.Equal(HttpStatusCode.BadRequest, downgrade.StatusCode);
    }

    [Fact]
    public async Task Billing_is_admin_only_and_scoped_to_the_organization()
    {
        var acme = await CreateOrgAsync();
        var globex = await CreateOrgAsync();
        var plans = await (await factory.CreateClient().GetAsync("/api/public/plans")).ReadDataAsync<List<PlanDto>>();
        await (await acme.Admin.Client.PostJsonAsync("/api/billing/change-plan",
            new ChangePlanRequest(plans.Single(p => p.Tier == PlanTier.Professional).Id))).ReadDataAsync<SubscriptionDetailDto>();

        Assert.Equal(HttpStatusCode.Forbidden, (await acme.Agent.Client.GetAsync("/api/billing/subscription")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await acme.Customer.Client.GetAsync("/api/billing/invoices")).StatusCode);

        var globexInvoices = await (await globex.Admin.Client.GetAsync("/api/billing/invoices")).ReadDataAsync<PagedResult<InvoiceDto>>();
        Assert.Empty(globexInvoices.Items);
        var globexSub = await (await globex.Admin.Client.GetAsync("/api/billing/subscription")).ReadDataAsync<SubscriptionDetailDto>();
        Assert.Equal(PlanTier.Free, globexSub.Plan.Tier);
    }

    [Fact]
    public async Task Cancelling_is_scheduled_for_period_end_and_can_be_resumed()
    {
        var org = await CreateOrgAsync();
        var plans = await (await factory.CreateClient().GetAsync("/api/public/plans")).ReadDataAsync<List<PlanDto>>();

        Assert.Equal(HttpStatusCode.BadRequest, (await org.Admin.Client.PostAsync("/api/billing/cancel", null)).StatusCode); // Free plan

        await (await org.Admin.Client.PostJsonAsync("/api/billing/change-plan",
            new ChangePlanRequest(plans.Single(p => p.Tier == PlanTier.Starter).Id))).ReadDataAsync<SubscriptionDetailDto>();
        var cancelled = await (await org.Admin.Client.PostAsync("/api/billing/cancel", null)).ReadDataAsync<SubscriptionDetailDto>();
        Assert.True(cancelled.CancelAtPeriodEnd);
        var resumed = await (await org.Admin.Client.PostAsync("/api/billing/resume", null)).ReadDataAsync<SubscriptionDetailDto>();
        Assert.False(resumed.CancelAtPeriodEnd);
    }
}
