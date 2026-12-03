using Microsoft.EntityFrameworkCore;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Infrastructure.Persistence.Seed;

/// <summary>Demo live-chat conversations and invoice history for a seeded organization (idempotent).</summary>
internal static class DemoChatBillingSeeder
{
    private sealed record Line(bool FromCustomer, string Text, int MinutesAfterStart);

    private sealed record Chat(ConversationStatus Status, int StartedMinutesAgo, bool Assigned, Line[] Lines);

    private static readonly Chat[] Chats =
    [
        new(ConversationStatus.WaitingForAgent, 6, false,
        [
            new(true, "Hi! Is there a way to export all our invoices as a single CSV file?", 0)
        ]),
        new(ConversationStatus.WithAgent, 45, true,
        [
            new(true, "Hello, our webhook endpoint stopped receiving events about an hour ago.", 0),
            new(false, "Hi! Thanks for reaching out. I can see delivery attempts failing with a TLS error on your side. Did your certificate change recently?", 3),
            new(true, "Oh, we renewed it this morning. Let me check the chain.", 6)
        ]),
        new(ConversationStatus.Closed, 60 * 26, true,
        [
            new(true, "Can I change the email address on my account?", 0),
            new(false, "Sure! Go to My profile and update it there; you'll get a confirmation email at the new address.", 2),
            new(true, "Done, thanks!", 5)
        ]),
        new(ConversationStatus.Closed, 60 * 72, true,
        [
            new(true, "Do you offer discounts for non-profits?", 0),
            new(false, "We do: 30% off any paid plan. I'll email you the application form now.", 4)
        ])
    ];

    public static async Task SeedAsync(AppDbContext db, Organization org, IReadOnlyList<ApplicationUser> users, CancellationToken ct)
    {
        await SeedChatsAsync(db, org, users, ct);
        await SeedInvoicesAsync(db, org, ct);
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedChatsAsync(AppDbContext db, Organization org, IReadOnlyList<ApplicationUser> users, CancellationToken ct)
    {
        if (await db.Conversations.IgnoreQueryFilters().AnyAsync(c => c.OrganizationId == org.Id, ct)) return;

        var roles = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id select new { ur.UserId, r.Name }).ToListAsync(ct);
        var customers = users.Where(u => roles.Any(r => r.UserId == u.Id && r.Name == Roles.Customer)).ToList();
        var agents = users.Where(u => roles.Any(r => r.UserId == u.Id && r.Name == Roles.SupportAgent)).ToList();
        if (customers.Count == 0 || agents.Count == 0) return;

        var now = DateTime.UtcNow;
        for (var i = 0; i < Chats.Length; i++)
        {
            var chat = Chats[i];
            var customer = customers[i % customers.Count];
            var agent = agents[i % agents.Count];
            var start = now.AddMinutes(-chat.StartedMinutesAgo);
            var last = start.AddMinutes(chat.Lines[^1].MinutesAfterStart);

            var conversation = new Conversation
            {
                OrganizationId = org.Id,
                CustomerId = customer.Id,
                AssignedAgentId = chat.Assigned ? agent.Id : null,
                Title = chat.Lines[0].Text.Length > 80 ? chat.Lines[0].Text[..79] + "…" : chat.Lines[0].Text,
                Status = chat.Status,
                Channel = TicketChannel.Chat,
                CreatedAt = start,
                LastMessageAt = last,
                ClosedAt = chat.Status == ConversationStatus.Closed ? last.AddMinutes(10) : null
            };
            db.Conversations.Add(conversation);

            if (chat.Assigned)
                db.ChatMessages.Add(new ChatMessage
                {
                    OrganizationId = org.Id, ConversationId = conversation.Id, Role = ChatMessageRole.System,
                    Content = $"{agent.FirstName} joined the conversation.", CreatedAt = start.AddMinutes(1)
                });

            foreach (var line in chat.Lines)
                db.ChatMessages.Add(new ChatMessage
                {
                    OrganizationId = org.Id,
                    ConversationId = conversation.Id,
                    SenderId = line.FromCustomer ? customer.Id : agent.Id,
                    Role = line.FromCustomer ? ChatMessageRole.User : ChatMessageRole.Agent,
                    Content = line.Text,
                    CreatedAt = start.AddMinutes(line.MinutesAfterStart)
                });

            if (chat.Status == ConversationStatus.Closed)
                db.ChatMessages.Add(new ChatMessage
                {
                    OrganizationId = org.Id, ConversationId = conversation.Id, Role = ChatMessageRole.System,
                    Content = "Conversation closed by the support team.", CreatedAt = last.AddMinutes(10)
                });
        }
    }

    private static async Task SeedInvoicesAsync(AppDbContext db, Organization org, CancellationToken ct)
    {
        if (await db.BillingRecords.IgnoreQueryFilters().AnyAsync(b => b.OrganizationId == org.Id, ct)) return;

        var subscription = await db.Subscriptions.IgnoreQueryFilters().Include(s => s.Plan)
            .FirstOrDefaultAsync(s => s.OrganizationId == org.Id, ct);
        if (subscription?.Plan is not { MonthlyPrice: > 0 } plan) return;

        // Three past monthly invoices ending at the current period start.
        for (var month = 3; month >= 1; month--)
        {
            var periodStart = subscription.CurrentPeriodStart.AddMonths(-month);
            db.BillingRecords.Add(new BillingRecord
            {
                OrganizationId = org.Id,
                SubscriptionId = subscription.Id,
                PlanId = plan.Id,
                InvoiceNumber = $"INV-{periodStart:yyyyMM}-{org.Slug.ToUpperInvariant()}",
                Amount = plan.MonthlyPrice,
                Currency = plan.Currency,
                Status = BillingStatus.Paid,
                PeriodStart = periodStart,
                PeriodEnd = periodStart.AddMonths(1),
                PaidAt = periodStart.AddHours(1),
                ExternalInvoiceId = $"mock_in_{org.Slug}_{periodStart:yyyyMM}",
                CreatedAt = periodStart
            });
        }
    }
}
