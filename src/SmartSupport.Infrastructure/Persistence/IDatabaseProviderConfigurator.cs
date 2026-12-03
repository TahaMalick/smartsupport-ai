using Microsoft.EntityFrameworkCore;

namespace SmartSupport.Infrastructure.Persistence;

/// <summary>
/// Optional override of the database provider. The application never registers one (SQL Server is
/// used); integration tests register one that configures in-memory SQLite, so the SQLite native
/// library is not shipped with the application.
/// </summary>
public interface IDatabaseProviderConfigurator
{
    void Configure(DbContextOptionsBuilder options);
}
