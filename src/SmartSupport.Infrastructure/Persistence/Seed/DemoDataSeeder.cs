using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSupport.Application.Common.Files;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Infrastructure.Persistence.Seed;

/// <summary>
/// Two demo tenants (Acme Cloud and Globex Retail) so tenant isolation can be demonstrated live.
/// Tickets, conversations and documents are seeded by the modules that own them (Phases 3-4).
/// </summary>
internal static class DemoDataSeeder
{
    private sealed record DemoUser(string Email, string First, string Last, string Role, string? Title = null);

    private sealed record DemoOrg(
        string Name, string Slug, string Industry, string Size, Guid PlanId, string Prefix, string Color, DemoUser[] Users);

    private static readonly DemoOrg[] Orgs =
    [
        new("Acme Cloud", "acme", "SaaS / Cloud hosting", "51-200", DatabaseInitializer.ProfessionalPlanId, "ACME", "#4F46E5",
        [
            new("admin@acme.demo", "Olivia", "Bennett", Roles.BusinessAdmin, "Head of Customer Experience"),
            new("sarah@acme.demo", "Sarah", "Khan", Roles.SupportAgent, "Senior Support Engineer"),
            new("mike@acme.demo", "Mike", "Torres", Roles.SupportAgent, "Support Specialist"),
            new("customer@acme.demo", "John", "Carter", Roles.Customer),
            new("emma.customer@acme.demo", "Emma", "Wilson", Roles.Customer)
        ]),
        new("Globex Retail", "globex", "E-commerce", "11-50", DatabaseInitializer.StarterPlanId, "GLX", "#0EA5E9",
        [
            new("admin@globex.demo", "Daniel", "Reyes", Roles.BusinessAdmin, "Operations Manager"),
            new("agent@globex.demo", "Priya", "Sharma", Roles.SupportAgent, "Support Agent"),
            new("customer@globex.demo", "Liam", "Murphy", Roles.Customer)
        ])
    ];

    private static readonly (string Name, string Color, string Description)[] Categories =
    [
        ("Billing", "#F59E0B", "Invoices, payments and refunds"),
        ("Technical Issue", "#EF4444", "Errors, outages and bugs"),
        ("Account", "#6366F1", "Login, profile and access"),
        ("Feature Request", "#10B981", "Ideas and product feedback"),
        ("General", "#6B7280", "Everything else")
    ];

    private static readonly string[] TagNames = ["vip", "bug", "refund", "onboarding", "integration", "urgent-followup"];

    public static async Task SeedAsync(AppDbContext db, UserManager<ApplicationUser> userManager, IFileStorage storage,
        string password, ILogger logger, CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        foreach (var demo in Orgs)
        {
            var existingOrg = await db.Organizations.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Slug == demo.Slug, ct);
            if (existingOrg is not null)
            {
                // Databases seeded before the ticket module existed still get demo tickets.
                var members = await db.Users.IgnoreQueryFilters().Where(u => u.OrganizationId == existingOrg.Id).ToListAsync(ct);
                await DemoTicketSeeder.SeedAsync(db, existingOrg, members, ct);
                await DemoChatBillingSeeder.SeedAsync(db, existingOrg, members, ct);
                if (members.FirstOrDefault(m => m.Email!.StartsWith("admin@", StringComparison.OrdinalIgnoreCase)) is { } admin)
                    await DemoKnowledgeSeeder.SeedAsync(db, storage, existingOrg, admin.Id, ct);
                continue;
            }

            var org = new Organization
            {
                Name = demo.Name, Slug = demo.Slug, Industry = demo.Industry, CompanySize = demo.Size,
                Website = $"https://{demo.Slug}.example.com", OnboardingCompletedAt = now
            };
            db.Organizations.Add(org);
            db.OrganizationSettings.Add(new OrganizationSettings
            {
                OrganizationId = org.Id, SupportEmail = $"support@{demo.Slug}.demo", TicketPrefix = demo.Prefix,
                PrimaryColor = demo.Color, AiAssistantName = $"{demo.Name.Split(' ')[0]} Assistant",
                AiGreeting = $"Hi! I'm the {demo.Name} assistant. Ask me anything about our products."
            });
            db.Subscriptions.Add(new Subscription
            {
                OrganizationId = org.Id, PlanId = demo.PlanId, Status = SubscriptionStatus.Active,
                CurrentPeriodStart = now.AddDays(-10), CurrentPeriodEnd = now.AddDays(20)
            });
            db.TicketCounters.Add(new TicketCounter { OrganizationId = org.Id });
            db.SlaPolicies.AddRange(
                new SlaPolicy { OrganizationId = org.Id, Priority = TicketPriority.Urgent, FirstResponseMinutes = 30, ResolutionMinutes = 240 },
                new SlaPolicy { OrganizationId = org.Id, Priority = TicketPriority.High, FirstResponseMinutes = 120, ResolutionMinutes = 1440 },
                new SlaPolicy { OrganizationId = org.Id, Priority = TicketPriority.Medium, FirstResponseMinutes = 480, ResolutionMinutes = 4320 },
                new SlaPolicy { OrganizationId = org.Id, Priority = TicketPriority.Low, FirstResponseMinutes = 1440, ResolutionMinutes = 7200 });
            db.TicketCategories.AddRange(Categories.Select(c => new TicketCategory
                { OrganizationId = org.Id, Name = c.Name, Color = c.Color, Description = c.Description }));
            db.Tags.AddRange(TagNames.Select(t => new Tag { OrganizationId = org.Id, Name = t }));
            db.DocumentCategories.AddRange(
                new DocumentCategory { OrganizationId = org.Id, Name = "Getting Started" },
                new DocumentCategory { OrganizationId = org.Id, Name = "Billing & Plans" },
                new DocumentCategory { OrganizationId = org.Id, Name = "Troubleshooting" });
            await db.SaveChangesAsync(ct);

            var created = new List<ApplicationUser>();
            foreach (var u in demo.Users)
            {
                var user = await DatabaseInitializer.EnsureUserAsync(userManager, org.Id, u.Email, u.First, u.Last, password, u.Role, u.Title);
                created.Add(user);
                if (u.Role is Roles.SupportAgent or Roles.BusinessAdmin)
                    db.AgentAvailability.Add(new AgentAvailability
                    {
                        OrganizationId = org.Id, UserId = user.Id,
                        Status = u.Role == Roles.SupportAgent ? AgentStatus.Online : AgentStatus.Away,
                        LastSeenAt = now
                    });
            }
            await db.SaveChangesAsync(ct);
            await DemoTicketSeeder.SeedAsync(db, org, created, ct);
            await DemoChatBillingSeeder.SeedAsync(db, org, created, ct);
            await DemoKnowledgeSeeder.SeedAsync(db, storage, org, created[0].Id, ct);
            logger.LogInformation("Seeded demo organization {Slug}", demo.Slug);
        }
    }
}
