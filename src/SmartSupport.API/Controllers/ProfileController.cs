using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartSupport.Application.Features.Auth;
using SmartSupport.Application.Features.Users;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Controllers;

/// <summary>The signed-in user's own profile, password and sessions. Available to every role.</summary>
[Route("api/profile")]
[Authorize]
public sealed class ProfileController(IProfileService profile, IAuthService auth) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<UserDto>>> Get(CancellationToken ct) =>
        Success(await profile.GetAsync(ct));

    [HttpPut]
    public async Task<ActionResult<ApiResponse<UserDto>>> Update(UpdateProfileRequest request, CancellationToken ct) =>
        Success(await profile.UpdateAsync(request, ct), "Profile updated.");

    /// <summary>Changes the password and signs out all other sessions.</summary>
    [HttpPost("change-password")]
    public async Task<ActionResult<ApiResponse>> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        await profile.ChangePasswordAsync(request, ct);
        return Success("Password changed. Other devices have been signed out.");
    }

    [HttpPost("resend-verification")]
    public async Task<ActionResult<ApiResponse>> ResendVerification(CancellationToken ct)
    {
        await auth.ResendEmailConfirmationAsync(ct);
        return Success("Verification email sent.");
    }

    [HttpGet("sessions")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SessionDto>>>> Sessions(CancellationToken ct) =>
        Success(await auth.GetSessionsAsync(ct));

    [HttpDelete("sessions/{sessionId:guid}")]
    public async Task<ActionResult<ApiResponse>> RevokeSession(Guid sessionId, CancellationToken ct)
    {
        await auth.RevokeSessionAsync(sessionId, ct);
        return Success("Session signed out.");
    }

    [HttpPost("sessions/revoke-others")]
    public async Task<ActionResult<ApiResponse>> RevokeOtherSessions(CancellationToken ct)
    {
        await auth.RevokeOtherSessionsAsync(ct);
        return Success("All other sessions signed out.");
    }
}
