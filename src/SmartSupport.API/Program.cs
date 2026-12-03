using Serilog;
using SmartSupport.API.Infrastructure;
using SmartSupport.Application;
using SmartSupport.Infrastructure;
using SmartSupport.Infrastructure.Persistence.Seed;

// Plain (non-reloadable) startup logger: a reloadable bootstrap logger can only be frozen once per
// process, which breaks when several WebApplicationFactory hosts start in the same test run.
Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, logger) => logger
        .ReadFrom.Configuration(context.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext()
        .Enrich.WithProperty("Application", "SmartSupport.API"));

    builder.Services
        .AddApplication()
        .AddInfrastructure(builder.Configuration)
        .AddApi(builder.Configuration);

    var app = builder.Build();

    app.UseForwardedHeaders();
    app.UseExceptionHandler();
    app.UseMiddleware<SecurityHeadersMiddleware>();
    app.UseSerilogRequestLogging();

    if (app.Configuration.GetValue("Swagger:Enabled", app.Environment.IsDevelopment()))
    {
        app.UseSwagger();
        app.UseSwaggerUI(o =>
        {
            o.SwaggerEndpoint("/swagger/v1/swagger.json", "SmartSupport AI v1");
            o.DocumentTitle = "SmartSupport AI API";
        });
    }

    if (app.Configuration.GetValue("Https:Redirect", false))
    {
        app.UseHsts();
        app.UseHttpsRedirection();
    }

    app.UseCors(ApiServiceExtensions.CorsPolicy);
    app.UseAuthentication();
    app.UseMiddleware<RequestLogContextMiddleware>();
    app.UseRateLimiter();
    app.UseAuthorization();

    app.MapControllers();
    app.MapHub<SmartSupport.API.Realtime.SupportHub>("/hubs/support");
    app.MapHealthChecks("/health").AllowAnonymous().DisableRateLimiting();

    await app.Services.InitializeDatabaseAsync();
    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "SmartSupport API terminated unexpectedly");
    throw;
}
finally
{
    await Log.CloseAndFlushAsync();
}

/// <summary>Exposed for WebApplicationFactory in integration tests.</summary>
public partial class Program;
