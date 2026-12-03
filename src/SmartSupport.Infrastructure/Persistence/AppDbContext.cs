using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Common;
using SmartSupport.Domain.Entities;

namespace SmartSupport.Infrastructure.Persistence;

public sealed class AppDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>, IApplicationDbContext
{
    private static readonly MethodInfo TenantFilterMethod =
        typeof(AppDbContext).GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo SoftDeleteFilterMethod =
        typeof(AppDbContext).GetMethod(nameof(ApplySoftDeleteFilter), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly ITenantProvider _tenantProvider;

    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantProvider tenantProvider) : base(options)
    {
        _tenantProvider = tenantProvider;
    }

    // Evaluated per query: EF Core parameterizes DbContext members referenced in query filters.
    private Guid? CurrentTenantId => _tenantProvider.TenantId;
    private bool HasTenant => _tenantProvider.TenantId != null;

    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<OrganizationSettings> OrganizationSettings => Set<OrganizationSettings>();
    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<BillingRecord> BillingRecords => Set<BillingRecord>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketCategory> TicketCategories => Set<TicketCategory>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<TicketTag> TicketTags => Set<TicketTag>();
    public DbSet<TicketMessage> TicketMessages => Set<TicketMessage>();
    public DbSet<TicketAttachment> TicketAttachments => Set<TicketAttachment>();
    public DbSet<TicketHistory> TicketHistory => Set<TicketHistory>();
    public DbSet<TicketCounter> TicketCounters => Set<TicketCounter>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<KnowledgeDocument> KnowledgeDocuments => Set<KnowledgeDocument>();
    public DbSet<DocumentCategory> DocumentCategories => Set<DocumentCategory>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<AgentAvailability> AgentAvailability => Set<AgentAvailability>();
    public DbSet<CustomerFeedback> CustomerFeedback => Set<CustomerFeedback>();
    public DbSet<AIUsageLog> AIUsageLogs => Set<AIUsageLog>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // No implicit cascades: SQL Server rejects multiple cascade paths, and accidental cascades
        // across tenant data are dangerous. Cascades are opted into per aggregate in the configurations.
        configurationBuilder.Conventions.Remove(typeof(CascadeDeleteConvention));

        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<decimal>().HavePrecision(18, 4);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        RenameIdentityTables(builder);
        AddTenantForeignKeys(builder);
        AddGlobalQueryFilters(builder);
    }

    private static void RenameIdentityTables(ModelBuilder builder)
    {
        builder.Entity<ApplicationUser>().ToTable("Users");
        builder.Entity<ApplicationRole>().ToTable("Roles");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims");
    }

    /// <summary>Every tenant-owned table gets an FK (and therefore an index) to Organizations.</summary>
    private static void AddTenantForeignKeys(ModelBuilder builder)
    {
        foreach (var entityType in builder.Model.GetEntityTypes().ToList())
        {
            if (!typeof(ITenantEntity).IsAssignableFrom(entityType.ClrType)) continue;
            if (entityType.GetForeignKeys().Any(fk => fk.PrincipalEntityType.ClrType == typeof(Organization))) continue;

            builder.Entity(entityType.ClrType)
                .HasOne(typeof(Organization))
                .WithMany()
                .HasForeignKey(nameof(ITenantEntity.OrganizationId))
                .OnDelete(DeleteBehavior.Restrict);
        }
    }

    private void AddGlobalQueryFilters(ModelBuilder builder)
    {
        foreach (var entityType in builder.Model.GetEntityTypes().Where(e => e.BaseType is null && !e.IsOwned()).ToList())
        {
            var clr = entityType.ClrType;
            if (typeof(ITenantEntity).IsAssignableFrom(clr))
                TenantFilterMethod.MakeGenericMethod(clr).Invoke(this, [builder]);
            if (typeof(ISoftDelete).IsAssignableFrom(clr))
                SoftDeleteFilterMethod.MakeGenericMethod(clr).Invoke(null, [builder]);
        }

        // Users and organizations are also read before a tenant is known (login, refresh, public
        // portal lookups), so they are only restricted once the caller has a tenant.
        builder.Entity<ApplicationUser>()
            .HasQueryFilter(QueryFilters.Tenant, u => !HasTenant || u.OrganizationId == CurrentTenantId);
        builder.Entity<Organization>()
            .HasQueryFilter(QueryFilters.Tenant, o => !HasTenant || o.Id == CurrentTenantId);
        builder.Entity<AuditLog>()
            .HasQueryFilter(QueryFilters.Tenant, a => a.OrganizationId == CurrentTenantId);
    }

    /// <summary>Strict: with no tenant in scope, tenant tables return no rows at all.</summary>
    private void ApplyTenantFilter<TEntity>(ModelBuilder builder) where TEntity : class, ITenantEntity =>
        builder.Entity<TEntity>().HasQueryFilter(QueryFilters.Tenant, e => e.OrganizationId == CurrentTenantId);

    private static void ApplySoftDeleteFilter<TEntity>(ModelBuilder builder) where TEntity : class, ISoftDelete =>
        builder.Entity<TEntity>().HasQueryFilter(QueryFilters.SoftDelete, e => !e.IsDeleted);
}
