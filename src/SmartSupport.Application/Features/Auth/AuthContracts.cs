namespace SmartSupport.Application.Features.Auth;

public sealed record RegisterOrganizationRequest(
    string OrganizationName,
    string OrganizationSlug,
    string FirstName,
    string LastName,
    string Email,
    string Password);

/// <summary>Customer self-signup on an organization's support portal.</summary>
public sealed record RegisterCustomerRequest(
    string OrganizationSlug,
    string FirstName,
    string LastName,
    string Email,
    string Password);

public sealed record LoginRequest(string Email, string Password);

public sealed record ForgotPasswordRequest(string Email);

public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);

public sealed record ConfirmEmailRequest(Guid UserId, string Token);

public sealed record UserDto(
    Guid Id,
    string Email,
    string FirstName,
    string LastName,
    string FullName,
    string? AvatarUrl,
    string? JobTitle,
    string? TimeZone,
    bool EmailConfirmed,
    IReadOnlyList<string> Roles,
    Guid? OrganizationId,
    string? OrganizationName,
    string? OrganizationSlug,
    bool OnboardingCompleted);

public sealed record AuthResponse(string AccessToken, DateTime AccessTokenExpiresAt, UserDto User);

/// <summary>Internal result: the refresh token is delivered by the API layer as an httpOnly cookie.</summary>
public sealed record AuthResult(AuthResponse Response, string RefreshToken, DateTime RefreshTokenExpiresAt);

public sealed record SessionDto(
    Guid Id,
    string? IpAddress,
    string? UserAgent,
    DateTime CreatedAt,
    DateTime? LastUsedAt,
    DateTime ExpiresAt,
    bool IsCurrent);
