using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using SmartSupport.Application.Common.Interfaces;

namespace SmartSupport.Infrastructure.Persistence;

/// <summary>
/// Used only by `dotnet ef` tooling (migrations). Reads the connection string from the
/// ConnectionStrings__DefaultConnection environment variable; falls back to local docker SQL Server.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
                               ?? "Server=localhost,1433;Database=SmartSupport;User Id=sa;Password=Your_strong_password123;TrustServerCertificate=True";

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .Options;

        return new AppDbContext(options, new NoTenantProvider());
    }

    private sealed class NoTenantProvider : ITenantProvider
    {
        public Guid? TenantId => null;
        public void UseTenant(Guid? tenantId) { }
    }
}
