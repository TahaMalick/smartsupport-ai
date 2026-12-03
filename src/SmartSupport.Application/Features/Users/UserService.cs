using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Identity;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Features.Auth;
using SmartSupport.Domain.Entities;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Users;

/// <summary>Team / user management inside the caller's organization (Business Admin).</summary>
public interface IUserService
{
    Task<PagedResult<TeamMemberDto>> ListAsync(UserListQuery query, CancellationToken ct = default);
    Task<TeamMemberDto> GetAsync(Guid userId, CancellationToken ct = default);
    Task<TeamMemberDto> ChangeRoleAsync(Guid userId, ChangeUserRoleRequest request, CancellationToken ct = default);
    Task<TeamMemberDto> SetActiveAsync(Guid userId, bool isActive, CancellationToken ct = default);
}

internal sealed class UserService(
    IApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    ICurrentUser currentUser,
    IAuthService authService,
    IPlanLimitService planLimits,
    IAuditService audit) : IUserService
{
    private static readonly Dictionary<string, Expression<Func<ApplicationUser, object?>>> SortKeys =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["name"] = u => u.FirstName,
            ["email"] = u => u.Email,
            ["createdAt"] = u => u.CreatedAt,
            ["lastLoginAt"] = u => u.LastLoginAt
        };

    public async Task<PagedResult<TeamMemberDto>> ListAsync(UserListQuery query, CancellationToken ct = default)
    {
        var users = TenantUsers();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            users = users.Where(u => u.FirstName.Contains(term) || u.LastName.Contains(term) || u.Email!.Contains(term));
        }

        if (query.IsActive is { } active)
            users = users.Where(u => u.IsActive == active);

        if (!string.IsNullOrWhiteSpace(query.Role))
        {
            var role = query.Role;
            users = users.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id &&
                                                            db.Roles.Any(r => r.Id == ur.RoleId && r.Name == role)));
        }

        return await Project(users.ApplySort(query, SortKeys, "createdAt")).ToPagedResultAsync(query, ct);
    }

    public async Task<TeamMemberDto> GetAsync(Guid userId, CancellationToken ct = default) =>
        await Project(TenantUsers().Where(u => u.Id == userId)).FirstOrDefaultAsync(ct)
        ?? throw NotFoundException.For("User", userId);

    public async Task<TeamMemberDto> ChangeRoleAsync(Guid userId, ChangeUserRoleRequest request, CancellationToken ct = default)
    {
        if (userId == currentUser.RequireUserId())
            throw new BadRequestException("You cannot change your own role.");

        var user = await FindTenantUserAsync(userId, ct);
        var currentRoles = await userManager.GetRolesAsync(user);
        if (currentRoles.Count == 1 && currentRoles[0] == request.Role)
            return await GetAsync(userId, ct);

        var becomesStaff = Roles.Staff.Contains(request.Role) && !currentRoles.Any(r => Roles.Staff.Contains(r));
        if (becomesStaff && user.IsActive)
            await planLimits.EnsureStaffSeatAvailableAsync(currentUser.RequireOrganizationId(), 1, ct);

        (await userManager.RemoveFromRolesAsync(user, currentRoles)).ThrowIfFailed();
        (await userManager.AddToRoleAsync(user, request.Role)).ThrowIfFailed();

        // Force re-authentication so the new role claims take effect immediately.
        await authService.RevokeAllSessionsForUserAsync(user.Id, "Role changed", null, ct);
        audit.Record("user.role_changed", nameof(ApplicationUser), user.Id.ToString(),
            new { from = currentRoles, to = request.Role });
        await db.SaveChangesAsync(ct);

        return await GetAsync(userId, ct);
    }

    public async Task<TeamMemberDto> SetActiveAsync(Guid userId, bool isActive, CancellationToken ct = default)
    {
        if (userId == currentUser.RequireUserId())
            throw new BadRequestException("You cannot change the status of your own account.");

        var user = await FindTenantUserAsync(userId, ct);
        if (user.IsActive == isActive) return await GetAsync(userId, ct);

        if (isActive)
        {
            var roles = await userManager.GetRolesAsync(user);
            if (roles.Any(r => Roles.Staff.Contains(r)))
                await planLimits.EnsureStaffSeatAvailableAsync(currentUser.RequireOrganizationId(), 1, ct);
        }

        user.IsActive = isActive;
        (await userManager.UpdateAsync(user)).ThrowIfFailed();

        if (!isActive)
            await authService.RevokeAllSessionsForUserAsync(user.Id, "Account deactivated", null, ct);

        audit.Record(isActive ? "user.activated" : "user.deactivated", nameof(ApplicationUser), user.Id.ToString());
        await db.SaveChangesAsync(ct);
        return await GetAsync(userId, ct);
    }

    /// <summary>
    /// The global query filter already scopes users to the tenant; the explicit predicate is
    /// defence in depth so a future filter change can never leak users across organizations.
    /// </summary>
    private IQueryable<ApplicationUser> TenantUsers()
    {
        var orgId = currentUser.RequireOrganizationId();
        return db.Users.AsNoTracking().Where(u => u.OrganizationId == orgId);
    }

    private async Task<ApplicationUser> FindTenantUserAsync(Guid userId, CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        return await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.OrganizationId == orgId, ct)
               ?? throw NotFoundException.For("User", userId);
    }

    private IQueryable<TeamMemberDto> Project(IQueryable<ApplicationUser> users) =>
        users.Select(u => new TeamMemberDto(
            u.Id,
            u.Email!,
            u.FirstName,
            u.LastName,
            u.AvatarUrl,
            u.JobTitle,
            db.UserRoles.Where(ur => ur.UserId == u.Id)
                .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name!)
                .ToList(),
            u.IsActive,
            u.EmailConfirmed,
            u.LastLoginAt,
            u.CreatedAt));
}
