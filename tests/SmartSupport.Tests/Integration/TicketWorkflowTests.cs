using System.Net;
using System.Net.Http.Headers;
using SmartSupport.Application.Features.Analytics;
using SmartSupport.Application.Features.Notifications;
using SmartSupport.Application.Features.Tickets;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;
using SmartSupport.Tests.Infrastructure;

namespace SmartSupport.Tests.Integration;

/// <summary>End-to-end ticket workflow through the HTTP API, including visibility and tenant isolation.</summary>
public sealed class TicketWorkflowTests(SmartSupportApiFactory factory) : IClassFixture<SmartSupportApiFactory>
{
    private sealed record Org(TestUser Admin, TestUser Agent, TestUser Customer, string Slug);

    private async Task<Org> CreateOrgAsync()
    {
        var admin = await factory.RegisterOrganizationAsync();
        var agent = await factory.InviteAndAcceptAsync(admin, Roles.SupportAgent);
        var slug = admin.Auth.User.OrganizationSlug!;
        var customer = await factory.RegisterCustomerAsync(slug);
        return new Org(admin, agent, customer, slug);
    }

    private static MultipartFormDataContent TicketForm(string subject, Guid? customerId = null,
        TicketPriority priority = TicketPriority.Medium, params (string Name, byte[] Content)[] files)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(subject), "subject" },
            { new StringContent($"Details about: {subject}"), "description" },
            { new StringContent(priority.ToString()), "priority" }
        };
        if (customerId is { } id) form.Add(new StringContent(id.ToString()), "customerId");
        AddFiles(form, files);
        return form;
    }

    private static MultipartFormDataContent MessageForm(string body, bool internalNote = false, params (string Name, byte[] Content)[] files)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(body), "body" },
            { new StringContent(internalNote ? "true" : "false"), "isInternalNote" }
        };
        AddFiles(form, files);
        return form;
    }

    private static void AddFiles(MultipartFormDataContent form, (string Name, byte[] Content)[] files)
    {
        foreach (var (name, content) in files)
        {
            var part = new ByteArrayContent(content);
            part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(part, "files", name);
        }
    }

    private static async Task<TicketDetailDto> CreateTicketAsync(TestUser user, string subject, Guid? customerId = null,
        TicketPriority priority = TicketPriority.Medium) =>
        await (await user.Client.PostAsync("/api/tickets", TicketForm(subject, customerId, priority))).ReadDataAsync<TicketDetailDto>();

    [Fact]
    public async Task Customer_ticket_gets_a_sequential_number_sla_targets_and_is_visible_to_staff()
    {
        var org = await CreateOrgAsync();

        var first = await CreateTicketAsync(org.Customer, "Cannot log in", priority: TicketPriority.Urgent);
        var second = await CreateTicketAsync(org.Customer, "Billing question");

        Assert.Equal(1, first.Ticket.Number);
        Assert.Equal(2, second.Ticket.Number);
        Assert.Equal("SS-00001", first.Ticket.Reference);
        Assert.Equal(TicketStatus.Open, first.Ticket.Status);
        Assert.NotNull(first.Ticket.FirstResponseDueAt);
        Assert.True(first.Ticket.ResolutionDueAt > first.Ticket.FirstResponseDueAt);
        Assert.Equal(SlaState.OnTrack, first.Ticket.Sla);

        var staffList = await (await org.Agent.Client.GetAsync("/api/tickets")).ReadDataAsync<PagedResult<TicketListItemDto>>();
        Assert.Equal(2, staffList.TotalCount);
    }

    [Fact]
    public async Task Ticket_numbers_are_independent_per_organization()
    {
        var acme = await CreateOrgAsync();
        var globex = await CreateOrgAsync();

        await CreateTicketAsync(acme.Customer, "A1");
        await CreateTicketAsync(acme.Customer, "A2");
        var globexFirst = await CreateTicketAsync(globex.Customer, "G1");

        Assert.Equal(1, globexFirst.Ticket.Number);
    }

    [Fact]
    public async Task Customers_only_see_their_own_tickets()
    {
        var org = await CreateOrgAsync();
        var otherCustomer = await factory.RegisterCustomerAsync(org.Slug);
        var ticket = await CreateTicketAsync(org.Customer, "Private problem");

        var otherList = await (await otherCustomer.Client.GetAsync("/api/tickets")).ReadDataAsync<PagedResult<TicketListItemDto>>();
        Assert.Empty(otherList.Items);
        Assert.Equal(HttpStatusCode.NotFound, (await otherCustomer.Client.GetAsync($"/api/tickets/{ticket.Ticket.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherCustomer.Client.PostAsync(
            $"/api/tickets/{ticket.Ticket.Id}/messages", MessageForm("me too"))).StatusCode);
    }

    [Fact]
    public async Task Another_organization_cannot_read_or_change_a_ticket()
    {
        var acme = await CreateOrgAsync();
        var globex = await CreateOrgAsync();
        var ticket = await CreateTicketAsync(acme.Customer, "Acme only");
        var id = ticket.Ticket.Id;

        var globexList = await (await globex.Admin.Client.GetAsync("/api/tickets")).ReadDataAsync<PagedResult<TicketListItemDto>>();
        Assert.DoesNotContain(globexList.Items, t => t.Id == id);

        Assert.Equal(HttpStatusCode.NotFound, (await globex.Admin.Client.GetAsync($"/api/tickets/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await globex.Agent.Client.PostAsync($"/api/tickets/{id}/messages", MessageForm("hijack"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await globex.Admin.Client.PutJsonAsync($"/api/tickets/{id}",
            new UpdateTicketRequest("x", TicketPriority.Low, TicketStatus.Closed, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await globex.Admin.Client.DeleteAsync($"/api/tickets/{id}")).StatusCode);

        // Cross-tenant assignment target is rejected too.
        var assign = await acme.Admin.Client.PostJsonAsync($"/api/tickets/{id}/assign", new AssignTicketRequest(globex.Agent.UserId));
        Assert.Equal(HttpStatusCode.BadRequest, assign.StatusCode);
    }

    [Fact]
    public async Task Internal_notes_are_hidden_from_customers_and_customers_cannot_write_them()
    {
        var org = await CreateOrgAsync();
        var ticket = await CreateTicketAsync(org.Customer, "Slow dashboard");
        var id = ticket.Ticket.Id;

        await (await org.Agent.Client.PostAsync($"/api/tickets/{id}/messages", MessageForm("Known issue, see INC-1", internalNote: true)))
            .ReadDataAsync<TicketDetailDto>();

        var staffView = await (await org.Agent.Client.GetAsync($"/api/tickets/{id}")).ReadDataAsync<TicketDetailDto>();
        var customerView = await (await org.Customer.Client.GetAsync($"/api/tickets/{id}")).ReadDataAsync<TicketDetailDto>();
        Assert.Single(staffView.Messages, m => m.IsInternalNote);
        Assert.DoesNotContain(customerView.Messages, m => m.IsInternalNote);

        var attempt = await org.Customer.Client.PostAsync($"/api/tickets/{id}/messages", MessageForm("sneaky", internalNote: true));
        Assert.Equal(HttpStatusCode.Forbidden, attempt.StatusCode);
    }

    [Fact]
    public async Task Staff_reply_records_first_response_assigns_and_notifies_the_customer()
    {
        var org = await CreateOrgAsync();
        var ticket = await CreateTicketAsync(org.Customer, "Need help");
        var id = ticket.Ticket.Id;

        var replied = await (await org.Agent.Client.PostAsync($"/api/tickets/{id}/messages", MessageForm("Happy to help!")))
            .ReadDataAsync<TicketDetailDto>();

        Assert.NotNull(replied.FirstRespondedAt);
        Assert.Equal(TicketStatus.InProgress, replied.Ticket.Status);
        Assert.Equal(org.Agent.UserId, replied.Ticket.AssignedAgent?.Id);

        var unread = await (await org.Customer.Client.GetAsync("/api/notifications/unread-count")).ReadDataAsync<int>();
        Assert.True(unread >= 1);
        var list = await (await org.Customer.Client.GetAsync("/api/notifications")).ReadDataAsync<PagedResult<NotificationDto>>();
        Assert.Contains(list.Items, n => n.Type == NotificationType.TicketReplied && n.Link == $"/tickets/{id}");

        // Customer replying to a ticket that waits on them moves it back to Open.
        await (await org.Agent.Client.PutJsonAsync($"/api/tickets/{id}",
            new UpdateTicketRequest(replied.Ticket.Subject, TicketPriority.Medium, TicketStatus.Pending, null))).ReadDataAsync<TicketDetailDto>();
        var reopened = await (await org.Customer.Client.PostAsync($"/api/tickets/{id}/messages", MessageForm("Here are the details")))
            .ReadDataAsync<TicketDetailDto>();
        Assert.Equal(TicketStatus.Open, reopened.Ticket.Status);
    }

    [Fact]
    public async Task Staff_must_choose_a_customer_and_customers_cannot_open_tickets_for_others()
    {
        var org = await CreateOrgAsync();

        var missing = await org.Agent.Client.PostAsync("/api/tickets", TicketForm("Phone call"));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);

        var onBehalf = await CreateTicketAsync(org.Agent, "Phone call", org.Customer.UserId);
        Assert.Equal(org.Customer.UserId, onBehalf.Ticket.Customer.Id);

        // A customer's customerId field is ignored: the ticket is always theirs.
        var other = await factory.RegisterCustomerAsync(org.Slug);
        var own = await CreateTicketAsync(other, "Mine", org.Customer.UserId);
        Assert.Equal(other.UserId, own.Ticket.Customer.Id);
    }

    [Fact]
    public async Task Attachments_are_validated_stored_and_downloadable_by_the_ticket_owner()
    {
        var org = await CreateOrgAsync();
        var text = "error: connection reset at 10:42"u8.ToArray();

        var created = await (await org.Customer.Client.PostAsync("/api/tickets",
            TicketForm("Crash log", null, TicketPriority.Medium, ("app.log", text)))).ReadDataAsync<TicketDetailDto>();
        var attachment = Assert.Single(created.Attachments);
        Assert.Equal("app.log", attachment.FileName);

        var download = await org.Customer.Client.GetAsync($"/api/tickets/{created.Ticket.Id}/attachments/{attachment.Id}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(text, await download.Content.ReadAsByteArrayAsync());

        var exe = await org.Customer.Client.PostAsync("/api/tickets", TicketForm("Malware", null, TicketPriority.Medium, ("setup.exe", new byte[] { 0x4D, 0x5A, 0x90, 0x00 })));
        Assert.Equal(HttpStatusCode.BadRequest, exe.StatusCode);

        var disguised = await org.Customer.Client.PostAsync("/api/tickets", TicketForm("Fake image", null, TicketPriority.Medium, ("photo.png", new byte[] { 0x4D, 0x5A, 0x90, 0x00 })));
        Assert.Equal(HttpStatusCode.BadRequest, disguised.StatusCode);
    }

    [Fact]
    public async Task Customers_cannot_download_attachments_of_internal_notes()
    {
        var org = await CreateOrgAsync();
        var ticket = await CreateTicketAsync(org.Customer, "Investigation");
        var withNote = await (await org.Agent.Client.PostAsync($"/api/tickets/{ticket.Ticket.Id}/messages",
            MessageForm("Internal trace attached", true, ("trace.txt", "stack trace"u8.ToArray())))).ReadDataAsync<TicketDetailDto>();
        var noteAttachment = withNote.Messages.Single(m => m.IsInternalNote).Attachments.Single();

        var response = await org.Customer.Client.GetAsync($"/api/tickets/{ticket.Ticket.Id}/attachments/{noteAttachment.Id}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Resolution_feedback_and_history_follow_the_rules()
    {
        var org = await CreateOrgAsync();
        var ticket = await CreateTicketAsync(org.Customer, "Refund please");
        var id = ticket.Ticket.Id;

        var early = await org.Customer.Client.PostJsonAsync($"/api/tickets/{id}/feedback", new TicketFeedbackRequest(5, null));
        Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);

        var resolved = await (await org.Agent.Client.PutJsonAsync($"/api/tickets/{id}",
            new UpdateTicketRequest("Refund please", TicketPriority.High, TicketStatus.Resolved, null))).ReadDataAsync<TicketDetailDto>();
        Assert.NotNull(resolved.ResolvedAt);
        Assert.Equal(SlaState.Met, resolved.Ticket.Sla);

        var rated = await (await org.Customer.Client.PostJsonAsync($"/api/tickets/{id}/feedback", new TicketFeedbackRequest(4, "Thanks")))
            .ReadDataAsync<TicketDetailDto>();
        Assert.Equal(4, rated.Feedback?.Rating);

        var history = await (await org.Agent.Client.GetAsync($"/api/tickets/{id}/history")).ReadDataAsync<List<TicketHistoryDto>>();
        Assert.Contains(history, h => h.Field == "priority" && h.NewValue == "High");
        Assert.Contains(history, h => h.Field == "status" && h.NewValue == "Resolved");
        Assert.Equal(HttpStatusCode.Forbidden, (await org.Customer.Client.GetAsync($"/api/tickets/{id}/history")).StatusCode);
    }

    [Fact]
    public async Task Only_admins_can_delete_and_deleted_tickets_disappear()
    {
        var org = await CreateOrgAsync();
        var ticket = await CreateTicketAsync(org.Customer, "Spam");
        var id = ticket.Ticket.Id;

        Assert.Equal(HttpStatusCode.Forbidden, (await org.Agent.Client.DeleteAsync($"/api/tickets/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await org.Admin.Client.DeleteAsync($"/api/tickets/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await org.Admin.Client.GetAsync($"/api/tickets/{id}")).StatusCode);
    }

    [Fact]
    public async Task Dashboard_analytics_reflect_real_ticket_data()
    {
        var org = await CreateOrgAsync();
        var a = await CreateTicketAsync(org.Customer, "One");
        await CreateTicketAsync(org.Customer, "Two");
        await (await org.Agent.Client.PostAsync($"/api/tickets/{a.Ticket.Id}/messages", MessageForm("On it"))).ReadDataAsync<TicketDetailDto>();
        await (await org.Agent.Client.PutJsonAsync($"/api/tickets/{a.Ticket.Id}",
            new UpdateTicketRequest("One", TicketPriority.Medium, TicketStatus.Resolved, null))).ReadDataAsync<TicketDetailDto>();

        var dashboard = await (await org.Admin.Client.GetAsync("/api/analytics/dashboard")).ReadDataAsync<DashboardAnalyticsDto>();

        Assert.Equal(2, dashboard.TotalTickets);
        Assert.Equal(1, dashboard.OpenTickets);
        Assert.Equal(1, dashboard.ResolvedTickets);
        Assert.NotNull(dashboard.AvgFirstResponseMinutes);
        Assert.Equal(100, dashboard.SlaCompliancePercent);
        Assert.Equal(2, dashboard.Volume[^1].Created);
        Assert.Contains(dashboard.AgentPerformance, p => p.AgentId == org.Agent.UserId && p.ResolvedLast30Days == 1);

        Assert.Equal(HttpStatusCode.Forbidden, (await org.Customer.Client.GetAsync("/api/analytics/dashboard")).StatusCode);
    }
}
