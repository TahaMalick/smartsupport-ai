namespace SmartSupport.Application.Common.Exceptions;

/// <summary>Base for expected, user-facing errors. Mapped to HTTP status codes by the API layer.</summary>
public abstract class AppException(string message, int statusCode) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class BadRequestException(string message) : AppException(message, 400);

public sealed class UnauthorizedException(string message = "Authentication failed.") : AppException(message, 401);

public sealed class ForbiddenException(string message = "You do not have permission to perform this action.")
    : AppException(message, 403);

/// <summary>
/// Also used for cross-tenant access: another tenant's resource is reported as "not found"
/// so its existence is never revealed.
/// </summary>
public sealed class NotFoundException(string message) : AppException(message, 404)
{
    public static NotFoundException For(string entity, object key) => new($"{entity} '{key}' was not found.");
}

public sealed class ConflictException(string message) : AppException(message, 409);

public sealed class ValidationException(IReadOnlyDictionary<string, string[]> errors)
    : AppException("One or more validation errors occurred.", 400)
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;

    public static ValidationException For(string field, string error) =>
        new(new Dictionary<string, string[]> { [field] = [error] });
}

/// <summary>Raised by the persistence layer when code tries to write another tenant's data.</summary>
public sealed class TenantViolationException(string message) : AppException(message, 403);
