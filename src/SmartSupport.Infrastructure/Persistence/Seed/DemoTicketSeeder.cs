using Microsoft.EntityFrameworkCore;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Infrastructure.Persistence.Seed;

/// <summary>
/// Realistic demo tickets for a seeded organization: spread over the last two weeks, with replies,
/// internal notes, assignments, tags, SLA outcomes (met and breached) and CSAT ratings, so the
/// dashboard and lists show meaningful data on first run. Deterministic (fixed random seed).
/// </summary>
internal static class DemoTicketSeeder
{
    private sealed record Template(
        string Subject, string Description, string Category, TicketPriority Priority, string[] Tags,
        string AgentReply, string? CustomerFollowUp, string? InternalNote);

    private static readonly Template[] SaasTemplates =
    [
        new("Can't sign in after enabling two-factor authentication",
            "Since turning on 2FA yesterday, the code from my authenticator app is always rejected. I've tried several times and I'm now locked out of the dashboard.",
            "Account", TicketPriority.High, ["urgent-followup"],
            "Sorry about this! Codes are rejected when the phone's clock drifts. Could you enable automatic time on your phone and try again? I've also reset your lockout so you can retry right away.",
            "That was it, the clock was 3 minutes off. Working now, thanks!", "Clock drift again. Consider showing a hint on the 2FA screen."),
        new("Invoice shows the wrong VAT number",
            "Our November invoice lists our old VAT number. We need a corrected invoice for our accounting team by Friday.",
            "Billing", TicketPriority.Medium, ["refund"],
            "Thanks for flagging this. I've updated the VAT number on your account and re-issued the November invoice; you'll find it under Billing > Invoices.",
            null, null),
        new("API returns 502 errors intermittently",
            "About 5% of our calls to /v2/deployments return 502 since this morning (UTC). Request IDs: d1f3-77a2, e9c1-0b44. This is affecting production.",
            "Technical Issue", TicketPriority.Urgent, ["bug", "integration"],
            "We've confirmed an issue with one load balancer node in eu-west and removed it from rotation. Error rates are back to normal; can you confirm on your side?",
            "Confirmed, no more 502s in the last hour.", "Linked to incident INC-2291. Post-mortem due Thursday."),
        new("How do I add a custom domain with SSL?",
            "We want to serve our app from app.ourcompany.com. Is SSL included and what DNS records do we need?",
            "General", TicketPriority.Low, ["onboarding"],
            "Yes, SSL certificates are issued automatically. Add a CNAME record from app.ourcompany.com to your-app.acmecloud.io, then add the domain under Settings > Domains. It usually goes live within 10 minutes.",
            null, null),
        new("Request: scheduled database backups to our own S3 bucket",
            "We'd like nightly backups exported to our own S3 bucket for compliance. Is this on the roadmap?",
            "Feature Request", TicketPriority.Low, [],
            "Great suggestion. I've shared it with the product team and added your vote. Today you can trigger exports via the API; I've attached a sample script to the docs link.",
            null, "3rd request this month for BYO-bucket backups."),
        new("Deployment stuck in 'building' for over an hour",
            "Our latest deployment has been in the building state for 70 minutes. Previous builds take about 4 minutes.",
            "Technical Issue", TicketPriority.High, ["bug"],
            "The build was waiting on a dependency mirror that timed out. I've restarted it and it completed in 3m 50s. We're adding a timeout so this fails fast in future.",
            null, null),
        new("Please refund the duplicate charge",
            "We were charged twice for the Professional plan on the 1st. Please refund the duplicate.",
            "Billing", TicketPriority.High, ["refund", "vip"],
            "You're right, the payment retried after a gateway timeout. The duplicate charge has been refunded; it can take 5-10 business days to appear.",
            "Thank you for sorting it out quickly.", null),
        new("Team member didn't receive the invitation email",
            "I invited our new developer twice but the email never arrives. Spam folder checked.",
            "Account", TicketPriority.Medium, ["onboarding"],
            "Their mail server was rejecting our sender. I've whitelisted the domain on our side; please resend the invitation from Team > Invitations.",
            null, null),
        new("Metrics dashboard is very slow to load",
            "The metrics page takes 20+ seconds to load for our largest project.",
            "Technical Issue", TicketPriority.Medium, ["bug"],
            "Thanks for the details. Large projects hit an unindexed query; a fix is rolling out this week. Meanwhile, narrowing the time range to 24h makes it load instantly.",
            "Any update on the fix?", "Fix is in release 4.18, ETA Thursday."),
        new("Can we get an audit log export?",
            "Our security team needs a CSV export of the audit log for the last 90 days.",
            "Feature Request", TicketPriority.Low, ["vip"],
            "You can export it from Settings > Security > Audit log; choose the 90-day range and click Export CSV.",
            null, null),
    ];

    private static readonly Template[] RetailTemplates =
    [
        new("Order #48213 hasn't arrived",
            "My order was supposed to arrive last Tuesday. Tracking hasn't updated for 6 days.",
            "General", TicketPriority.High, ["urgent-followup"],
            "I'm sorry for the wait. The courier confirmed the parcel was delayed at the regional hub; it's now out for delivery and should arrive tomorrow.",
            "It arrived this morning, thanks.", null),
        new("Wrong size delivered",
            "I ordered a medium jacket but received a large. How do I exchange it?",
            "General", TicketPriority.Medium, ["refund"],
            "Sorry about the mix-up! I've emailed you a prepaid return label and reserved a medium for you; it ships as soon as the return is scanned.",
            null, null),
        new("Discount code SAVE20 not working",
            "The checkout says the code is invalid, but the email says it's valid until Sunday.",
            "Billing", TicketPriority.Medium, ["bug"],
            "The code was limited to full-price items and your cart had a sale item. I've applied a 20% credit to your order manually.",
            "Perfect, thank you!", "Make the code restrictions clearer in the campaign email."),
        new("Charged but order not confirmed",
            "My card was charged but I never got a confirmation email and the order isn't in my account.",
            "Billing", TicketPriority.Urgent, ["refund", "vip"],
            "The payment went through but the order failed to save. I've created the order manually; confirmation #48390 is on its way to your inbox.",
            null, "Payment webhook timeout, see engineering ticket PAY-118."),
        new("Can I change my delivery address?",
            "I just placed order #48402 and realised the address is my old one.",
            "Account", TicketPriority.High, [],
            "Done! I've updated the address before the order was packed.",
            null, null),
        new("Do you ship to Canada?",
            "I'd like to order from Toronto. Do you ship there, and how much is shipping?",
            "General", TicketPriority.Low, [],
            "Yes, we ship to Canada! Standard shipping is $12 and takes 5-8 business days; duties are included.",
            null, null),
    ];

    public static async Task SeedAsync(AppDbContext db, Organization org, IReadOnlyList<ApplicationUser> users, CancellationToken ct)
    {
        if (await db.Tickets.IgnoreQueryFilters().AnyAsync(t => t.OrganizationId == org.Id, ct)) return;

        var roles = await (from ur in db.UserRoles
                           join r in db.Roles on ur.RoleId equals r.Id
                           select new { ur.UserId, r.Name }).ToListAsync(ct);
        var agents = users.Where(u => roles.Any(r => r.UserId == u.Id && (r.Name == Roles.SupportAgent || r.Name == Roles.BusinessAdmin))).ToList();
        var customers = users.Where(u => roles.Any(r => r.UserId == u.Id && r.Name == Roles.Customer)).ToList();
        if (agents.Count == 0 || customers.Count == 0) return;

        var categories = await db.TicketCategories.IgnoreQueryFilters().Where(c => c.OrganizationId == org.Id).ToListAsync(ct);
        var tags = await db.Tags.IgnoreQueryFilters().Where(t => t.OrganizationId == org.Id).ToListAsync(ct);
        var slas = await db.SlaPolicies.IgnoreQueryFilters().Where(s => s.OrganizationId == org.Id).ToListAsync(ct);

        var templates = org.Slug == "acme" ? SaasTemplates : RetailTemplates;
        var ticketCount = org.Slug == "acme" ? 28 : 14;
        var random = new Random(org.Slug.Sum(c => (int)c) * 7919); // stable seed (string.GetHashCode is randomized per process)
        var now = DateTime.UtcNow;
        var number = 0;

        for (var i = 0; i < ticketCount; i++)
        {
            var template = templates[i % templates.Length];
            var customer = customers[random.Next(customers.Count)];
            var agent = agents[random.Next(agents.Count)];
            var sla = slas.FirstOrDefault(s => s.Priority == template.Priority);

            // Older tickets are mostly resolved, the newest ones are still in the queue.
            var createdAt = now.AddDays(-13 + 13.0 * i / ticketCount).AddHours(-random.Next(0, 10)).AddMinutes(-random.Next(0, 60));
            var age = now - createdAt;
            var status = age.TotalDays switch
            {
                > 6 => random.Next(10) < 8 ? TicketStatus.Closed : TicketStatus.Resolved,
                > 3 => random.Next(10) switch { < 5 => TicketStatus.Resolved, < 7 => TicketStatus.Pending, _ => TicketStatus.InProgress },
                > 1 => random.Next(10) switch { < 3 => TicketStatus.Resolved, < 6 => TicketStatus.InProgress, < 8 => TicketStatus.Pending, _ => TicketStatus.Open },
                _ => random.Next(10) < 6 ? TicketStatus.Open : TicketStatus.InProgress
            };

            var responded = status != TicketStatus.Open || random.Next(3) == 0;
            // Mostly within SLA; roughly one in six responses is late so breach reporting has data.
            var firstResponseMinutes = sla is null ? 60 : sla.FirstResponseMinutes * (random.Next(6) == 0 ? 1.4 : random.NextDouble() * 0.8 + 0.1);
            var firstRespondedAt = responded ? createdAt.AddMinutes(Math.Min(firstResponseMinutes, Math.Max(5, age.TotalMinutes - 1))) : (DateTime?)null;
            DateTime? resolvedAt = status is TicketStatus.Resolved or TicketStatus.Closed
                ? createdAt.AddMinutes(Math.Min((sla?.ResolutionMinutes ?? 1440) * (random.Next(7) == 0 ? 1.3 : random.NextDouble() * 0.85 + 0.1), age.TotalMinutes - 1))
                : null;
            if (resolvedAt is not null && firstRespondedAt is not null && resolvedAt < firstRespondedAt) resolvedAt = firstRespondedAt.Value.AddMinutes(20);

            var ticket = new Ticket
            {
                OrganizationId = org.Id,
                Number = ++number,
                Subject = template.Subject,
                Description = template.Description,
                Priority = template.Priority,
                Status = status,
                Channel = random.Next(4) == 0 ? TicketChannel.Email : TicketChannel.Web,
                CategoryId = categories.FirstOrDefault(c => c.Name == template.Category)?.Id,
                CustomerId = customer.Id,
                AssignedAgentId = status == TicketStatus.Open && random.Next(2) == 0 ? null : agent.Id,
                CreatedAt = createdAt,
                UpdatedAt = resolvedAt ?? firstRespondedAt ?? createdAt,
                FirstResponseDueAt = sla is null ? null : createdAt.AddMinutes(sla.FirstResponseMinutes),
                ResolutionDueAt = sla is null ? null : createdAt.AddMinutes(sla.ResolutionMinutes),
                FirstRespondedAt = firstRespondedAt,
                ResolvedAt = resolvedAt,
                ClosedAt = status == TicketStatus.Closed ? resolvedAt?.AddHours(24) is { } c && c < now ? c : resolvedAt : null
            };
            ticket.SlaBreached =
                (ticket.FirstResponseDueAt is { } fd && (firstRespondedAt ?? now) > fd) ||
                (ticket.ResolutionDueAt is { } rd && (resolvedAt ?? now) > rd);
            db.Tickets.Add(ticket);

            foreach (var tagName in template.Tags)
                if (tags.FirstOrDefault(t => t.Name == tagName) is { } tag)
                    db.TicketTags.Add(new TicketTag { TicketId = ticket.Id, TagId = tag.Id, OrganizationId = org.Id });

            AddHistory(db, ticket, null, "created", null, null, createdAt);

            if (firstRespondedAt is { } replyAt)
            {
                if (template.InternalNote is not null)
                    AddMessage(db, ticket, agent.Id, MessageAuthorType.Agent, template.InternalNote, true, replyAt.AddMinutes(-3));
                AddMessage(db, ticket, agent.Id, MessageAuthorType.Agent, template.AgentReply, false, replyAt);
                AddHistory(db, ticket, agent.Id, "assigned", "assignee", null, $"{agent.FirstName} {agent.LastName}", replyAt.AddMinutes(-5));

                if (template.CustomerFollowUp is not null)
                {
                    var followUpAt = replyAt.AddMinutes(30 + random.Next(240));
                    if (followUpAt < now) AddMessage(db, ticket, customer.Id, MessageAuthorType.Customer, template.CustomerFollowUp, false, followUpAt);
                }
            }

            if (resolvedAt is { } doneAt)
            {
                AddHistory(db, ticket, agent.Id, "status_changed", "status", "InProgress", "Resolved", doneAt);
                if (random.Next(10) < 7)
                {
                    db.CustomerFeedback.Add(new CustomerFeedback
                    {
                        OrganizationId = org.Id,
                        TicketId = ticket.Id,
                        CustomerId = customer.Id,
                        Rating = random.Next(10) switch { < 6 => 5, < 8 => 4, < 9 => 3, _ => 2 },
                        Comment = random.Next(3) == 0 ? "Quick and helpful, thank you." : null,
                        CreatedAt = doneAt.AddHours(2) < now ? doneAt.AddHours(2) : now
                    });
                }
            }
        }

        var counter = await db.TicketCounters.FirstOrDefaultAsync(c => c.OrganizationId == org.Id, ct);
        if (counter is null) db.TicketCounters.Add(new TicketCounter { OrganizationId = org.Id, LastNumber = number });
        else counter.LastNumber = number;

        await db.SaveChangesAsync(ct);
    }

    private static void AddMessage(AppDbContext db, Ticket ticket, Guid authorId, MessageAuthorType type, string body, bool internalNote, DateTime at) =>
        db.TicketMessages.Add(new TicketMessage
        {
            OrganizationId = ticket.OrganizationId,
            TicketId = ticket.Id,
            AuthorId = authorId,
            AuthorType = type,
            Body = body,
            IsInternalNote = internalNote,
            CreatedAt = at
        });

    private static void AddHistory(AppDbContext db, Ticket ticket, Guid? actorId, string action, string? field, string? oldValue, string? newValue, DateTime at) =>
        db.TicketHistory.Add(new TicketHistory
        {
            OrganizationId = ticket.OrganizationId,
            TicketId = ticket.Id,
            ActorId = actorId,
            Action = action,
            Field = field,
            OldValue = oldValue,
            NewValue = newValue,
            CreatedAt = at
        });
}
