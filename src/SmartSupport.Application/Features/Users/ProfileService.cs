using Microsoft.AspNetCore.Identity;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Identity;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Features.Auth;
using SmartSupport.Domain.Entities;

namespace SmartSupport.Application.Features.Users;

/// <summary>The signed-in user's own profile.</summary>
public interface IProfileService
{
    Task<UserDto> GetAsync(CancellationToken ct = default);
    Task<UserDto> UpdateAsync(UpdateProfileRequest request, CancellationToken ct = default);
    Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default);
}

internal sealed class ProfileService(
    UserManager<ApplicationUser> userManager,
    ICurrentUser currentUser,
    IAuthService authService,
    IAuditService audit,
    IApplicationDbContext db) : IProfileService
{
    public async Task<UserDto> GetAsync(CancellationToken ct = default) =>
        await authService.BuildUserDtoAsync(await LoadAsync(), ct);

    public async Task<UserDto> UpdateAsync(UpdateProfileRequest request, CancellationToken ct = default)
    {
        var user = await LoadAsync();
        user.FirstName = request.FirstName.Trim();
        user.LastName = request.LastName.Trim();
        user.JobTitle = string.IsNullOrWhiteSpace(request.JobTitle) ? null : request.JobTitle.Trim();
        user.TimeZone = string.IsNullOrWhiteSpace(request.TimeZone) ? null : request.TimeZone;
        user.AvatarUrl = string.IsNullOrWhiteSpace(request.AvatarUrl) ? null : request.AvatarUrl;
        (await userManager.UpdateAsync(user)).ThrowIfFailed();
        return await authService.BuildUserDtoAsync(user, ct);
    }

    public async Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default)
    {
        var user = await LoadAsync();
        (await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword)).ThrowIfFailed();

        // Keep the current device signed in, sign out everywhere else.
        await authService.RevokeAllSessionsForUserAsync(user.Id, "Password changed", currentUser.SessionId, ct);
        audit.Record("auth.password_changed", nameof(ApplicationUser), user.Id.ToString());
        await db.SaveChangesAsync(ct);
    }

    private async Task<ApplicationUser> LoadAsync() =>
        await userManager.FindByIdAsync(currentUser.RequireUserId().ToString())
        ?? throw new UnauthorizedException();
}
