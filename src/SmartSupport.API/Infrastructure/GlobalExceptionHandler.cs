using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Infrastructure;

/// <summary>
/// Converts every unhandled exception into the standard ApiResponse envelope.
/// Expected errors (AppException) keep their message; unexpected ones are logged with a trace id
/// and returned as a generic 500 so internals never leak to clients.
/// </summary>
public sealed class GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, IHostEnvironment env) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;

        var (status, response) = exception switch
        {
            ValidationException v => (v.StatusCode, ApiResponse.Fail(v.Message, v.Errors, traceId)),
            TenantViolationException t => LogSecurity(t, t.StatusCode, traceId),
            AppException a => (a.StatusCode, ApiResponse.Fail(a.Message, null, traceId)),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict,
                ApiResponse.Fail("The record was changed by someone else. Reload and try again.", null, traceId)),
            OperationCanceledException when context.RequestAborted.IsCancellationRequested => (499, ApiResponse.Fail("Request cancelled.", null, traceId)),
            BadHttpRequestException b => (b.StatusCode, ApiResponse.Fail("Malformed request.", null, traceId)),
            _ => LogUnexpected(exception, traceId)
        };

        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(response, ct);
        return true;
    }

    private (int, ApiResponse) LogSecurity(Exception ex, int status, string traceId)
    {
        logger.LogWarning(ex, "Tenant isolation violation blocked. TraceId {TraceId}", traceId);
        return (status, ApiResponse.Fail("You do not have access to this resource.", null, traceId));
    }

    private (int, ApiResponse) LogUnexpected(Exception ex, string traceId)
    {
        logger.LogError(ex, "Unhandled exception. TraceId {TraceId}", traceId);
        var message = env.IsDevelopment() ? ex.Message : "An unexpected error occurred.";
        return (StatusCodes.Status500InternalServerError, ApiResponse.Fail(message, null, traceId));
    }
}
