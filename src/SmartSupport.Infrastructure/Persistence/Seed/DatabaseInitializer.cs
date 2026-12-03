using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSupport.Application.Common.Files;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Infrastructure.Persistence.Seed;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    public bool ApplyMigrationsOnStartup { get; set; } = true;

    /// <summary>
    /// When no EF migrations exist yet, create the schema with EnsureCreated instead of failing.
    /// Development convenience only; production must run real migrations.
    /// </summary>
    public bool AllowEnsureCreatedFallback { get; set; }

    public bool SeedDemoData { get; set; }
}

public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public string? SuperAdminEmail { get; set; }
    public string? SuperAdminPassword { get; set; }

    /// <summary>Password for every seeded demo account. Never set this in production.</summary>
    public string? DemoPassword { get; set; }
}

public static class DatabaseInitializer
{
    // Fixed ids keep seed data stable across environments and migrations.
    public static readonly Guid FreePlanId = Guid.Parse("0193a000-0000-7000-8000-000000000001");
    public static readonly Guid StarterPlanId = Guid.Parse("0193a000-0000-7000-8000-000000000002");
    public static readonly Guid ProfessionalPlanId = Guid.Parse("0193a000-0000-7000-8000-000000000003");
    public static readonly Guid EnterprisePlanId = Guid.Parse("0193a000-0000-7000-8000-000000000004");

    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var options = sp.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        var seed = sp.GetRequiredService<IOptions<SeedOptions>>().Value;
        var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseInitializer");

        if (options.ApplyMigrationsOnStartup)
            await ApplySchemaAsync(db, options, logger, ct);

        await SeedRolesAsync(sp.GetRequiredService<RoleManager<ApplicationRole>>());
        await SeedPlansAsync(db, ct);

        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        if (!string.IsNullOrWhiteSpace(seed.SuperAdminEmail) && !string.IsNullOrWhiteSpace(seed.SuperAdminPassword))
            await EnsureUserAsync(userManager, null, seed.SuperAdminEmail, "Platform", "Admin", seed.SuperAdminPassword, Roles.SuperAdmin);

        if (options.SeedDemoData)
        {
            if (string.IsNullOrWhiteSpace(seed.DemoPassword))
                logger.LogWarning("Database:SeedDemoData is true but Seed:DemoPassword is empty; demo data skipped");
            else
                await DemoDataSeeder.SeedAsync(db, userManager, sp.GetRequiredService<IFileStorage>(), seed.DemoPassword, logger, ct);
        }
    }

    private static async Task ApplySchemaAsync(AppDbContext db, DatabaseOptions options, ILogger logger, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer()) // test providers (SQLite): build the schema from the model
        {
            await db.Database.EnsureCreatedAsync(ct);
            return;
        }

        if (!db.Database.GetMigrations().Any())
        {
            if (!options.AllowEnsureCreatedFallback)
                throw new InvalidOperationException(
                    "No EF Core migrations found. Run scripts/add-migration.sh InitialCreate (see README).");

            logger.LogWarning("No EF Core migrations found; creating schema with EnsureCreated (development fallback). " +
                              "Generate migrations with scripts/add-migration.sh before deploying.");
            await db.Database.EnsureCreatedAsync(ct);
            return;
        }

        logger.LogInformation("Applying EF Core migrations");
        await db.Database.MigrateAsync(ct);
    }

    private static async Task SeedRolesAsync(RoleManager<ApplicationRole> roleManager)
    {
        var descriptions = new Dictionary<string, string>
        {
            [Roles.SuperAdmin] = "Platform operator: manages organizations, plans and platform settings.",
            [Roles.BusinessAdmin] = "Organization owner/admin: team, settings, knowledge base, billing.",
            [Roles.SupportAgent] = "Handles tickets and live conversations.",
            [Roles.Customer] = "End customer: own tickets and conversations only."
        };

        foreach (var (name, description) in descriptions)
        {
            if (await roleManager.RoleExistsAsync(name)) continue;
            var result = await roleManager.CreateAsync(new ApplicationRole(name, description));
            if (!result.Succeeded)
                throw new InvalidOperationException($"Failed to seed role {name}: {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }
    }

    private static async Task SeedPlansAsync(AppDbContext db, CancellationToken ct)
    {
        Plan[] plans =
        [
            new() { Id = FreePlanId, Name = "Free", Tier = PlanTier.Free, SortOrder = 0, MonthlyPrice = 0m,
                Description = "Get started with AI-assisted support.",
                MaxAgents = 2, MaxTicketsPerMonth = 100, MaxAiTokensPerMonth = 50_000, MaxDocuments = 10, MaxStorageMb = 100 },
            new() { Id = StarterPlanId, Name = "Starter", Tier = PlanTier.Starter, SortOrder = 1, MonthlyPrice = 29m,
                Description = "For small teams getting serious about support.",
                MaxAgents = 5, MaxTicketsPerMonth = 1_000, MaxAiTokensPerMonth = 500_000, MaxDocuments = 50, MaxStorageMb = 1_024 },
            new() { Id = ProfessionalPlanId, Name = "Professional", Tier = PlanTier.Professional, SortOrder = 2, MonthlyPrice = 99m,
                Description = "Advanced automation and analytics for growing teams.",
                MaxAgents = 20, MaxTicketsPerMonth = 10_000, MaxAiTokensPerMonth = 5_000_000, MaxDocuments = 500, MaxStorageMb = 10_240 },
            new() { Id = EnterprisePlanId, Name = "Enterprise", Tier = PlanTier.Enterprise, SortOrder = 3, MonthlyPrice = 499m,
                Description = "Unlimited scale, priority support and custom limits." }
        ];

        var existing = await db.Plans.Select(p => p.Id).ToListAsync(ct);
        var missing = plans.Where(p => !existing.Contains(p.Id)).ToList();
        if (missing.Count == 0) return;

        db.Plans.AddRange(missing);
        await db.SaveChangesAsync(ct);
    }

    internal static async Task<ApplicationUser> EnsureUserAsync(UserManager<ApplicationUser> userManager, Guid? organizationId,
        string email, string firstName, string lastName, string password, string role, string? jobTitle = null)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is not null) return user;

        user = new ApplicationUser
        {
            OrganizationId = organizationId,
            Email = email,
            UserName = email,
            EmailConfirmed = true,
            FirstName = firstName,
            LastName = lastName,
            JobTitle = jobTitle
        };

        var created = await userManager.CreateAsync(user, password);
        if (!created.Succeeded)
            throw new InvalidOperationException($"Failed to seed user {email}: {string.Join(", ", created.Errors.Select(e => e.Description))}");
        await userManager.AddToRoleAsync(user, role);
        return user;
    }
}
