using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;
using SmartSupport.API.Controllers;
using SmartSupport.API.Realtime;
using SmartSupport.API.Services;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Infrastructure.Identity;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Infrastructure;

public static class ApiServiceExtensions
{
    public const string CorsPolicy = "frontend";

    public static IServiceCollection AddApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<CurrentUserService>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUserService>());
        services.AddScoped<ITenantProvider>(sp => sp.GetRequiredService<CurrentUserService>());
        services.AddOptions<AuthCookieOptions>().Bind(configuration.GetSection(AuthCookieOptions.SectionName));

        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails();

        services.AddControllers(o => o.Filters.Add<ValidationFilter>())
            .AddJsonOptions(o =>
            {
                o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
                o.JsonSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
                o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            });

        // Model-binding errors (malformed JSON, wrong types) use the same envelope as validation errors.
        services.Configure<ApiBehaviorOptions>(o => o.InvalidModelStateResponseFactory = ctx =>
        {
            var errors = ctx.ModelState
                .Where(kv => kv.Value?.Errors.Count > 0)
                .ToDictionary(
                    kv => string.IsNullOrEmpty(kv.Key) ? "body" : System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(kv.Key.TrimStart('$', '.')),
                    kv => kv.Value!.Errors.Select(e => string.IsNullOrEmpty(e.ErrorMessage) ? "Invalid value." : e.ErrorMessage).ToArray());
            return new BadRequestObjectResult(
                ApiResponse.Fail("The request is invalid.", errors, ctx.HttpContext.TraceIdentifier));
        });

        // Real-time (live chat, notifications). Redis backplane when configured, for multi-instance deployments.
        var signalR = services.AddSignalR(o => o.MaximumReceiveMessageSize = 64 * 1024)
            .AddJsonProtocol(o =>
            {
                o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
                o.PayloadSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
            });
        var redis = configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redis))
            signalR.AddStackExchangeRedis(redis, o => o.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal("smartsupport"));
        services.AddSingleton<IRealtimeNotifier, SignalRRealtimeNotifier>();

        services.AddJwtAuthentication(configuration);
        services.AddAuthorizationPolicies();
        services.AddApiRateLimiting(configuration);
        services.AddSwagger();

        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:5173"];
        services.AddCors(o => o.AddPolicy(CorsPolicy, p => p
            .WithOrigins(origins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()
            .WithExposedHeaders("X-Trace-Id")));

        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            // Behind Azure Container Apps / App Service the proxy addresses are not fixed.
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
        });

        return services;
    }

    private static void AddJwtAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false; // keep short claim names: sub, role, org_id, sid
                o.TokenValidationParameters = jwt.CreateValidationParameters();
                o.Events = new JwtBearerEvents
                {
                    // SignalR (Phase 6) sends the token in the query string for WebSockets.
                    OnMessageReceived = ctx =>
                    {
                        var token = ctx.Request.Query["access_token"];
                        if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                            ctx.Token = token;
                        return Task.CompletedTask;
                    },
                    // Revoked sessions are rejected immediately, not at access-token expiry.
                    OnTokenValidated = async ctx =>
                    {
                        var sid = ctx.Principal?.FindFirst(CustomClaims.SessionId)?.Value;
                        if (!Guid.TryParse(sid, out var sessionId))
                        {
                            ctx.Fail("Missing session.");
                            return;
                        }
                        var store = ctx.HttpContext.RequestServices.GetRequiredService<ISessionRevocationStore>();
                        if (await store.IsRevokedAsync(sessionId, ctx.HttpContext.RequestAborted))
                            ctx.Fail("Session revoked.");
                    },
                    OnChallenge = async ctx =>
                    {
                        ctx.HandleResponse();
                        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        await ctx.Response.WriteAsJsonAsync(ApiResponse.Fail(
                            "Authentication required.", null, ctx.HttpContext.TraceIdentifier));
                    },
                    OnForbidden = async ctx =>
                    {
                        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                        await ctx.Response.WriteAsJsonAsync(ApiResponse.Fail(
                            "You do not have permission to perform this action.", null, ctx.HttpContext.TraceIdentifier));
                    }
                };
            });
    }

    private static void AddAuthorizationPolicies(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            // Secure by default: every endpoint requires authentication unless marked [AllowAnonymous].
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.SuperAdmin, p => p.RequireRole(Roles.SuperAdmin))
            .AddPolicy(Policies.TenantMember, p => p.RequireClaim(CustomClaims.OrganizationId))
            .AddPolicy(Policies.BusinessAdmin, p => p
                .RequireClaim(CustomClaims.OrganizationId)
                .RequireRole(Roles.BusinessAdmin))
            .AddPolicy(Policies.Staff, p => p
                .RequireClaim(CustomClaims.OrganizationId)
                .RequireRole(Roles.BusinessAdmin, Roles.SupportAgent));
    }

    private static void AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var globalPermits = configuration.GetValue("RateLimiting:GlobalPermitsPerMinute", 300);
        var authPermits = configuration.GetValue("RateLimiting:AuthPermitsPerMinute", 10);
        var aiPermits = configuration.GetValue("RateLimiting:AiPermitsPerMinute", 20);

        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (ctx, ct) =>
            {
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    ctx.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
                await ctx.HttpContext.Response.WriteAsJsonAsync(
                    ApiResponse.Fail("Too many requests. Please slow down.", null, ctx.HttpContext.TraceIdentifier), ct);
            };

            // Per user when signed in, otherwise per client IP.
            o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
            {
                var key = http.User.FindFirst(CustomClaims.Subject)?.Value
                          ?? http.Connection.RemoteIpAddress?.ToString() ?? "anonymous";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = globalPermits,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                });
            });

            // Brute-force protection for login, registration and recovery.
            o.AddPolicy(RateLimitPolicies.Auth, http =>
                RateLimitPartition.GetFixedWindowLimiter(
                    http.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = authPermits,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));

            // AI calls cost money: a tighter per-user budget on top of the global limit and the monthly token quota.
            o.AddPolicy(RateLimitPolicies.Ai, http =>
                RateLimitPartition.GetFixedWindowLimiter(
                    http.User.FindFirst(CustomClaims.Subject)?.Value ?? http.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = aiPermits,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
        });
    }

    private static void AddSwagger(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "SmartSupport AI API",
                Version = "v1",
                Description = "Smarter Support. Faster Solutions. Happier Customers. " +
                              "All responses use the ApiResponse envelope { success, data, message, errors, traceId }."
            });

            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                In = ParameterLocation.Header,
                Description = "Paste the accessToken returned by /api/auth/login."
            });
            c.AddSecurityRequirement(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
                    Array.Empty<string>()
                }
            });

            var xml = Path.Combine(AppContext.BaseDirectory, "SmartSupport.API.xml");
            if (File.Exists(xml)) c.IncludeXmlComments(xml);
        });
    }
}
