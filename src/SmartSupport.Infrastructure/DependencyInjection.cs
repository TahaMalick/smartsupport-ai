using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Ai;
using SmartSupport.Application.Common.Files;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Entities;
using SmartSupport.Application.Features.Billing;
using SmartSupport.Infrastructure.Ai;
using SmartSupport.Infrastructure.Billing;
using SmartSupport.Infrastructure.Email;
using SmartSupport.Infrastructure.Identity;
using SmartSupport.Infrastructure.Knowledge;
using SmartSupport.Infrastructure.Persistence;
using SmartSupport.Infrastructure.Persistence.Interceptors;
using SmartSupport.Infrastructure.Persistence.Seed;
using SmartSupport.Infrastructure.Services;
using SmartSupport.Infrastructure.Storage;

namespace SmartSupport.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);

        services.AddOptions<AppOptions>().Bind(configuration.GetSection(AppOptions.SectionName));
        services.AddOptions<DatabaseOptions>().Bind(configuration.GetSection(DatabaseOptions.SectionName));
        services.AddOptions<SeedOptions>().Bind(configuration.GetSection(SeedOptions.SectionName));
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName));
        services.AddOptions<StorageOptions>().Bind(configuration.GetSection(StorageOptions.SectionName));
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(o => System.Text.Encoding.UTF8.GetByteCount(o.SigningKey) >= 32,
                "Jwt:SigningKey must be at least 32 bytes. Set the Jwt__SigningKey environment variable.")
            .Validate(o => o.AccessTokenMinutes is > 0 and <= 60, "Jwt:AccessTokenMinutes must be 1-60.")
            .Validate(o => o.RefreshTokenDays is > 0 and <= 90, "Jwt:RefreshTokenDays must be 1-90.")
            .ValidateOnStart();

        AddPersistence(services, configuration);
        AddIdentity(services, configuration);
        AddCaching(services, configuration);

        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<ISessionRevocationStore, DistributedCacheSessionRevocationStore>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        // Clearly labelled development mock until a real provider (e.g. Stripe) is configured.
        services.AddSingleton<IPaymentProvider, MockPaymentProvider>();

        var emailProvider = configuration[$"{EmailOptions.SectionName}:Provider"] ?? "Development";
        if (string.Equals(emailProvider, "Smtp", StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        else
            services.AddSingleton<IEmailSender, DevelopmentEmailSender>();

        AddAi(services, configuration);

        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");

        return services;
    }

    /// <summary>
    /// AI provider, vector store and document indexing. Without an OpenAI key the labelled development mock is
    /// used; without a VectorDb connection string vectors are kept in the main database (development fallback).
    /// </summary>
    private static void AddAi(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OpenAiOptions>().Bind(configuration.GetSection(OpenAiOptions.SectionName));
        services.AddOptions<KnowledgeOptions>().Bind(configuration.GetSection(KnowledgeOptions.SectionName));

        if (!string.IsNullOrWhiteSpace(configuration[$"{OpenAiOptions.SectionName}:ApiKey"]))
        {
            services.AddHttpClient<IAiClient, OpenAiClient>((sp, http) =>
                OpenAiClient.Configure(http, sp.GetRequiredService<IOptions<OpenAiOptions>>().Value));
        }
        else
        {
            services.AddSingleton<IAiClient, DevelopmentMockAiClient>();
        }

        var vectorDb = configuration.GetConnectionString("VectorDb");
        if (!string.IsNullOrWhiteSpace(vectorDb))
        {
            services.AddSingleton(_ => NpgsqlDataSource.Create(vectorDb));
            services.AddSingleton<IVectorStore, PgVectorStore>();
        }
        else
        {
            services.AddScoped<IVectorStore, SqlVectorStore>();
        }

        services.AddSingleton<ITextExtractor, TextExtractor>();

        var background = configuration.GetValue($"{KnowledgeOptions.SectionName}:BackgroundProcessing", true);
        if (background)
        {
            services.AddSingleton<ChannelDocumentIndexingQueue>();
            services.AddSingleton<IDocumentIndexingQueue>(sp => sp.GetRequiredService<ChannelDocumentIndexingQueue>());
            services.AddHostedService<DocumentIndexingWorker>();
        }
        else
        {
            services.AddScoped<IDocumentIndexingQueue, InlineDocumentIndexingQueue>();
        }
    }

    private static void AddPersistence(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
                               ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");

        services.AddScoped<AuditableEntityInterceptor>();
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            // Tests register an IDatabaseProviderConfigurator (in-memory SQLite); the app always uses SQL Server.
            if (sp.GetService<IDatabaseProviderConfigurator>() is { } custom)
            {
                custom.Configure(options);
            }
            else
            {
                options.UseSqlServer(connectionString, sql =>
                {
                    sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
                    sql.EnableRetryOnFailure(maxRetryCount: 5);
                });
            }

            options.AddInterceptors(sp.GetRequiredService<AuditableEntityInterceptor>());
            // Expected with tenant filters on principals (e.g. Organization); the dependents are filtered too.
            options.ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));
        });

        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<AppDbContext>());
    }

    private static void AddIdentity(IServiceCollection services, IConfiguration configuration)
    {
        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 8;
                o.Password.RequireDigit = true;
                o.Password.RequireLowercase = true;
                o.Password.RequireUppercase = true;
                o.Password.RequireNonAlphanumeric = true;
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(2));

        // Keys must survive restarts (and be shared between instances) or reset/verify links break.
        var dataProtection = services.AddDataProtection().SetApplicationName("SmartSupportAI");
        var keysPath = configuration["DataProtection:KeysPath"];
        if (!string.IsNullOrWhiteSpace(keysPath))
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
    }

    private static void AddCaching(IServiceCollection services, IConfiguration configuration)
    {
        var redis = configuration.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redis))
        {
            services.AddDistributedMemoryCache();
            return;
        }

        services.AddStackExchangeRedisCache(o =>
        {
            o.Configuration = redis;
            o.InstanceName = "smartsupport:";
        });
    }
}
