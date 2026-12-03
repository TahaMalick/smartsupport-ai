using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common.Ai;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Infrastructure.Ai;
using SmartSupport.Infrastructure.Knowledge;
using SmartSupport.Infrastructure.Persistence;

namespace SmartSupport.Tests.Infrastructure;

/// <summary>
/// Boots the real API (real middleware, auth, filters, EF Core model) against a private
/// in-memory SQLite database. Each factory instance gets its own database.
/// </summary>
public sealed class SmartSupportApiFactory : WebApplicationFactory<Program>
{
    public const string Password = "Str0ng!Passw0rd";
    public const string SuperAdminEmail = "root@platform.test";

    private readonly SqliteConnection _keepAlive;
    private readonly string _connectionString;

    public CapturingEmailSender Emails { get; } = new();

    public SmartSupportApiFactory()
    {
        // A named shared-cache in-memory DB lives as long as at least one connection is open.
        _connectionString = $"Data Source=ss-tests-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", _connectionString);
        builder.UseSetting("Database:SeedDemoData", "false");
        builder.UseSetting("Jwt:SigningKey", "integration-tests-signing-key-0123456789abcdef");
        builder.UseSetting("Auth:RefreshCookieSecure", "false"); // TestServer speaks plain http
        builder.UseSetting("RateLimiting:AuthPermitsPerMinute", "100000");
        builder.UseSetting("RateLimiting:GlobalPermitsPerMinute", "100000");
        builder.UseSetting("RateLimiting:AiPermitsPerMinute", "100000");
        // Index uploads inside the request (SQLite in-memory must not be used from a background thread),
        // and always use the offline development AI provider and the in-database vector store.
        builder.UseSetting("Knowledge:BackgroundProcessing", "false");
        builder.UseSetting("OpenAI:ApiKey", "");
        builder.UseSetting("ConnectionStrings:VectorDb", "");
        builder.UseSetting("Storage:LocalPath", Path.Combine(Path.GetTempPath(), $"ss-tests-uploads-{Guid.NewGuid():N}"));
        builder.UseSetting("Seed:SuperAdminEmail", SuperAdminEmail);
        builder.UseSetting("Seed:SuperAdminPassword", Password);

        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IDatabaseProviderConfigurator>(new SqliteConfigurator(_connectionString));
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);

            // Deterministic AI stack regardless of the developer's environment variables.
            services.RemoveAll<IAiClient>();
            services.AddSingleton<IAiClient, DevelopmentMockAiClient>();
            services.RemoveAll<IVectorStore>();
            services.AddScoped<IVectorStore, SqlVectorStore>();
            services.RemoveAll<IDocumentIndexingQueue>();
            services.AddScoped<IDocumentIndexingQueue, InlineDocumentIndexingQueue>();
            var worker = services.FirstOrDefault(d => d.ImplementationType == typeof(DocumentIndexingWorker));
            if (worker is not null) services.Remove(worker);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _keepAlive.Dispose();
    }
}

internal sealed class SqliteConfigurator(string connectionString) : IDatabaseProviderConfigurator
{
    public void Configure(DbContextOptionsBuilder options) => options.UseSqlite(connectionString);
}

/// <summary>Records outgoing emails so tests can follow verification, reset and invitation links.</summary>
public sealed partial class CapturingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public IReadOnlyCollection<EmailMessage> Messages => _messages;

    public Task SendAsync(EmailMessage message, CancellationToken ct = default)
    {
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    /// <summary>Returns the query-string values of the action link in the latest email to <paramref name="to"/>.</summary>
    public IReadOnlyDictionary<string, string> LatestLinkQuery(string to, string subjectContains)
    {
        var message = _messages.LastOrDefault(m =>
                          string.Equals(m.To, to, StringComparison.OrdinalIgnoreCase) &&
                          m.Subject.Contains(subjectContains, StringComparison.OrdinalIgnoreCase))
                      ?? throw new InvalidOperationException($"No '{subjectContains}' email was sent to {to}.");

        var url = LinkRegex().Match(message.TextBody!).Value;
        var query = new Uri(url).Query.TrimStart('?');
        return query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p.Length > 1 ? p[1] : string.Empty));
    }

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex LinkRegex();
}
