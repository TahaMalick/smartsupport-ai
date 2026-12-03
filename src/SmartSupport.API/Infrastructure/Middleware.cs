using Serilog.Context;
using SmartSupport.Application.Common.Interfaces;

namespace SmartSupport.API.Infrastructure;

/// <summary>Adds UserId / TenantId / TraceId to every log event written during the request.</summary>
public sealed class RequestLogContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, ICurrentUser currentUser)
    {
        using (LogContext.PushProperty("UserId", currentUser.UserId))
        using (LogContext.PushProperty("TenantId", currentUser.OrganizationId))
        using (LogContext.PushProperty("TraceId", context.TraceIdentifier))
        {
            context.Response.Headers["X-Trace-Id"] = context.TraceIdentifier;
            await next(context);
        }
    }
}

/// <summary>Conservative security headers for a JSON API.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        if (!context.Request.Path.StartsWithSegments("/swagger"))
            headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
        return next(context);
    }
}
