namespace SmartSupport.Shared.Results;

/// <summary>
/// Standard envelope returned by every API endpoint, success or failure.
/// The frontend relies on this exact shape (see frontend src/types/api.ts).
/// </summary>
public class ApiResponse
{
    public bool Success { get; init; }
    public string? Message { get; init; }

    /// <summary>Field-level validation errors keyed by property name (camelCase).</summary>
    public IReadOnlyDictionary<string, string[]>? Errors { get; init; }

    /// <summary>Correlation id to quote when reporting a problem; matches the server log entry.</summary>
    public string? TraceId { get; init; }

    public static ApiResponse Ok(string? message = null) => new() { Success = true, Message = message };

    public static ApiResponse Fail(
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null,
        string? traceId = null) =>
        new() { Success = false, Message = message, Errors = errors, TraceId = traceId };
}

public sealed class ApiResponse<T> : ApiResponse
{
    public T? Data { get; init; }

    public static ApiResponse<T> Ok(T data, string? message = null) =>
        new() { Success = true, Data = data, Message = message };
}
