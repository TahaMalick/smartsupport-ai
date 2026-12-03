using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Entities;
using SmartSupport.Infrastructure.Persistence;
using SmartSupport.Infrastructure.Persistence.Interceptors;

namespace SmartSupport.Tests.Unit;

/// <summary>
/// Database-level tenant isolation: read isolation via global query filters and write isolation
/// via the SaveChanges interceptor, independent of any API or service code.
/// </summary>
public sealed class TenantQueryFilterTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Guid _orgA = Guid.CreateVersion7();
    private readonly Guid _orgB = Guid.CreateVersion7();

    public TenantQueryFilterTests()
    {
        _connection.Open();
        using var db = CreateContext(null);
        db.Database.EnsureCreated();

        db.Organizations.AddRange(
            new Organization { Id = _orgA, Name = "Acme", Slug = "acme" },
            new Organization { Id = _orgB, Name = "Globex", Slug = "globex" });
        db.Tags.AddRange(
            new Tag { OrganizationId = _orgA, Name = "a-vip" },
            new Tag { OrganizationId = _orgA, Name = "a-bug" },
            new Tag { OrganizationId = _orgB, Name = "b-vip" });
        db.TicketCategories.AddRange(
            new TicketCategory { OrganizationId = _orgA, Name = "Billing" },
            new TicketCategory { OrganizationId = _orgB, Name = "Billing" });
        db.Users.AddRange(
            new ApplicationUser { OrganizationId = _orgA, UserName = "a@a.test", NormalizedEmail = "A@A.TEST", Email = "a@a.test" },
            new ApplicationUser { OrganizationId = _orgB, UserName = "b@b.test", NormalizedEmail = "B@B.TEST", Email = "b@b.test" });
        db.SaveChanges();
    }

    private AppDbContext CreateContext(Guid? tenantId)
    {
        var tenant = new TestTenantProvider(tenantId);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(new AuditableEntityInterceptor(tenant, TimeProvider.System))
            .Options;
        return new AppDbContext(options, tenant);
    }

    [Fact]
    public void Queries_only_return_rows_of_the_current_tenant()
    {
        using var a = CreateContext(_orgA);
        using var b = CreateContext(_orgB);

        Assert.Equal(new[] { "a-bug", "a-vip" }, a.Tags.OrderBy(t => t.Name).Select(t => t.Name).ToList());
        Assert.Equal(new[] { "b-vip" }, b.Tags.Select(t => t.Name).ToList());
        Assert.All(a.Users.ToList(), u => Assert.Equal(_orgA, u.OrganizationId));
        Assert.Equal(_orgA, Assert.Single(a.Organizations.ToList()).Id);
    }

    [Fact]
    public void Lookup_by_id_of_another_tenants_row_returns_nothing()
    {
        using var a = CreateContext(_orgA);
        using var b = CreateContext(_orgB);
        var bTagId = b.Tags.Select(t => t.Id).First();

        Assert.Null(a.Tags.FirstOrDefault(t => t.Id == bTagId));
        Assert.Null(a.Tags.Find(bTagId));
    }

    [Fact]
    public void Without_a_tenant_tenant_tables_are_empty_unless_filters_are_explicitly_ignored()
    {
        using var anonymous = CreateContext(null);

        Assert.Empty(anonymous.Tags.ToList());
        Assert.Equal(3, anonymous.Tags.IgnoreQueryFilters().Count());
    }

    [Fact]
    public void New_rows_are_stamped_with_the_current_tenant()
    {
        using (var a = CreateContext(_orgA))
        {
            a.Tags.Add(new Tag { Name = "stamped" });
            a.SaveChanges();
        }

        using var check = CreateContext(null);
        var tag = check.Tags.IgnoreQueryFilters().Single(t => t.Name == "stamped");
        Assert.Equal(_orgA, tag.OrganizationId);
        Assert.NotEqual(default, tag.CreatedAt);
    }

    [Fact]
    public void Inserting_a_row_for_another_tenant_is_rejected()
    {
        using var a = CreateContext(_orgA);
        a.Tags.Add(new Tag { OrganizationId = _orgB, Name = "smuggled" });

        Assert.Throws<TenantViolationException>(() => a.SaveChanges());
    }

    [Fact]
    public void Modifying_another_tenants_row_is_rejected_even_if_filters_are_bypassed()
    {
        using var a = CreateContext(_orgA);
        var foreign = a.Tags.IgnoreQueryFilters().First(t => t.OrganizationId == _orgB);
        foreign.Name = "hijacked";

        Assert.Throws<TenantViolationException>(() => a.SaveChanges());
    }

    [Fact]
    public void Moving_a_row_to_another_tenant_is_rejected()
    {
        using var a = CreateContext(_orgA);
        var own = a.Tags.First();
        own.OrganizationId = _orgB;

        Assert.Throws<TenantViolationException>(() => a.SaveChanges());
    }

    [Fact]
    public void Modifying_a_user_of_another_tenant_is_rejected()
    {
        using var a = CreateContext(_orgA);
        var foreignUser = a.Users.IgnoreQueryFilters().First(u => u.OrganizationId == _orgB);
        foreignUser.FirstName = "Hacked";

        Assert.Throws<TenantViolationException>(() => a.SaveChanges());
    }

    [Fact]
    public void Deleting_a_soft_deletable_row_hides_it_but_keeps_it_in_the_database()
    {
        using (var a = CreateContext(_orgA))
        {
            a.TicketCategories.Remove(a.TicketCategories.Single());
            a.SaveChanges();
        }

        using var check = CreateContext(_orgA);
        Assert.Empty(check.TicketCategories.ToList());
        var deleted = check.TicketCategories.IgnoreQueryFilters([QueryFilters.SoftDelete]).Single();
        Assert.True(deleted.IsDeleted);
        Assert.NotNull(deleted.DeletedAt);
    }

    public void Dispose() => _connection.Dispose();

    private sealed class TestTenantProvider(Guid? tenantId) : ITenantProvider
    {
        public Guid? TenantId { get; private set; } = tenantId;
        public void UseTenant(Guid? id) => TenantId = id;
    }
}
