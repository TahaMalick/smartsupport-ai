using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Features.Auth;
using SmartSupport.Application.Features.Invitations;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Controllers;

public sealed class AuthCookieOptions
{
    public const string SectionName = "Auth";
    public string RefreshCookieName { get; set; } = "ss_refresh";
    public bool RefreshCookieSecure { get; set; } = true;
}

/// <summary>
/// Registration, sign-in, token refresh and account recovery. Credential-bearing endpoints use the strict
/// "auth" rate limit; refresh/logout use the global limit so normal page reloads are never throttled.
/// </summary>
[Route("api/auth")]
[AllowAnonymous]
public sealed class AuthController(
    IAuthService auth,
    IInvitationService invitations,
    IOptions<AuthCookieOptions> cookieOptions) : ApiControllerBase
{
    private const string CookiePath = "/api/auth";
    private readonly AuthCookieOptions _cookie = cookieOptions.Value;

    /// <summary>Create a new organization (tenant) and its first Business Admin.</summary>
    [HttpPost("register-organization")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<ApiResponse<AuthResponse>>> RegisterOrganization(RegisterOrganizationRequest request, CancellationToken ct) =>
        Issue(await auth.RegisterOrganizationAsync(request, ct), "Organization created. Check your inbox to verify your email.");

    /// <summary>Customer self-registration on an organization's support portal.</summary>
    [HttpPost("register-customer")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<ApiResponse<AuthResponse>>> RegisterCustomer(RegisterCustomerRequest request, CancellationToken ct) =>
        Issue(await auth.RegisterCustomerAsync(request, ct), "Account created.");

    [HttpPost("login")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<ApiResponse<AuthResponse>>> Login(LoginRequest request, CancellationToken ct) =>
        Issue(await auth.LoginAsync(request, ct));

    /// <summary>
    /// Rotates the refresh token and returns a new access token. Browsers send the token as the
    /// httpOnly cookie; non-browser clients may use the X-Refresh-Token header.
    /// Re-using an already rotated token revokes the whole session.
    /// </summary>
    [HttpPost("refresh")]
    public async Task<ActionResult<ApiResponse<AuthResponse>>> Refresh(CancellationToken ct)
    {
        try
        {
            return Issue(await auth.RefreshAsync(ReadRefreshToken(), ct));
        }
        catch (AppException ex) when (ex.StatusCode is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden)
        {
            // Handled here (not by the global handler, which resets headers) so the stale cookie is cleared.
            ClearCookie();
            return StatusCode(ex.StatusCode, ApiResponse.Fail(ex.Message, null, HttpContext.TraceIdentifier));
        }
    }

    [HttpPost("logout")]
    public async Task<ActionResult<ApiResponse>> Logout(CancellationToken ct)
    {
        await auth.LogoutAsync(ReadRefreshToken(), ct);
        ClearCookie();
        return Success("Signed out.");
    }

    /// <summary>Always returns success so it cannot be used to discover registered emails.</summary>
    [HttpPost("forgot-password")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<ApiResponse>> ForgotPassword(ForgotPasswordRequest request, CancellationToken ct)
    {
        await auth.ForgotPasswordAsync(request, ct);
        return Success("If an account exists for that email, a reset link has been sent.");
    }

    [HttpPost("reset-password")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<ApiResponse>> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
    {
        await auth.ResetPasswordAsync(request, ct);
        return Success("Password updated. Please sign in with your new password.");
    }

    [HttpPost("confirm-email")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<ApiResponse>> ConfirmEmail(ConfirmEmailRequest request, CancellationToken ct)
    {
        await auth.ConfirmEmailAsync(request, ct);
        return Success("Email verified.");
    }

    /// <summary>Shows the organization and role an invitation is for.</summary>
    [HttpGet("invitations/{token}")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<ApiResponse<InvitationPreviewDto>>> PreviewInvitation(string token, CancellationToken ct) =>
        Success(await invitations.PreviewAsync(token, ct));

    /// <summary>Accepts a team invitation: creates the account and signs in.</summary>
    [HttpPost("accept-invitation")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<ApiResponse<AuthResponse>>> AcceptInvitation(AcceptInvitationRequest request, CancellationToken ct) =>
        Issue(await invitations.AcceptAsync(request, ct), "Welcome aboard!");

    private ActionResult<ApiResponse<AuthResponse>> Issue(AuthResult result, string? message = null)
    {
        Response.Cookies.Append(_cookie.RefreshCookieName, result.RefreshToken, new CookieOptions
        {
            HttpOnly = true,
            Secure = _cookie.RefreshCookieSecure,
            SameSite = SameSiteMode.Strict,
            Path = CookiePath,
            Expires = result.RefreshTokenExpiresAt,
            IsEssential = true
        });
        Response.Headers.CacheControl = "no-store";
        return Success(result.Response, message);
    }

    private string? ReadRefreshToken() =>
        Request.Cookies[_cookie.RefreshCookieName] is { Length: > 0 } cookie
            ? cookie
            : Request.Headers["X-Refresh-Token"].FirstOrDefault();

    private void ClearCookie() =>
        Response.Cookies.Delete(_cookie.RefreshCookieName, new CookieOptions
        {
            HttpOnly = true, Secure = _cookie.RefreshCookieSecure, SameSite = SameSiteMode.Strict, Path = CookiePath
        });
}
