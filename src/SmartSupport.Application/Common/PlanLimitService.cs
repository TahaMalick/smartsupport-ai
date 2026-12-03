using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Application.Common;

public interface IPlanLimitService
{
    /// <summary>Throws if adding <paramref name="additionalSeats"/> staff would exceed the plan's agent limit.</summary>
    Task EnsureStaffSeatAvailableAsync(Guid organizationId, int additionalSeats = 1, CancellationToken ct = default);
}

internal sealed class PlanLimitService(IApplicationDbContext db) : IPlanLimitService
{
    public async Task EnsureStaffSeatAvailableAsync(Guid organizationId, int additionalSeats = 1, CancellationToken ct = default)
    {
        var maxAgents = await db.Subscriptions
            .Where(s => s.OrganizationId == organizationId)
            .Select(s => s.Plan!.MaxAgents)
            .FirstOrDefaultAsync(ct);

        if (maxAgents is null) return; // unlimited (or no subscription row yet)

        var staffRoleIds = db.Roles.Where(r => Roles.Staff.Contains(r.Name!)).Select(r => r.Id);

        var activeStaff = await db.Users
            .Where(u => u.OrganizationId == organizationId && u.IsActive)
            .CountAsync(u => db.UserRoles.Any(ur => ur.UserId == u.Id && staffRoleIds.Contains(ur.RoleId)), ct);

        var pendingStaffInvites = await db.Invitations
            .CountAsync(i => i.OrganizationId == organizationId
                             && i.Status == InvitationStatus.Pending
                             && Roles.Staff.Contains(i.Role), ct);

        if (activeStaff + pendingStaffInvites + additionalSeats > maxAgents)
            throw new ForbiddenException(
                $"Your plan allows {maxAgents} team members. Upgrade your subscription to add more.");
    }
}
