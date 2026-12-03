using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Team;

public sealed record AgentDto(Guid Id, string Name, string? Email, string? AvatarUrl, string Role, AgentStatus Status, int ActiveTickets);

public sealed record CustomerSummaryDto(Guid Id, string Name, string? Email, string? AvatarUrl, int TicketCount, DateTime CreatedAt);

public sealed record SetAvailabilityRequest(AgentStatus Status);

public sealed class SetAvailabilityRequestValidator : AbstractValidator<SetAvailabilityRequest>
{
    public SetAvailabilityRequestValidator() => RuleFor(x => x.Status).IsInEnum();
}

/// <summary>Lookups staff need while working tickets: who can be assigned, and which customers exist.</summary>
public interface ITeamDirectoryService
{
    Task<IReadOnlyList<AgentDto>> ListAgentsAsync(CancellationToken ct = default);
    Task<PagedResult<CustomerSummaryDto>> ListCustomersAsync(PageQuery query, CancellationToken ct = default);
    Task<AgentDto> SetMyAvailabilityAsync(SetAvailabilityRequest request, CancellationToken ct = default);
}

internal sealed class TeamDirectoryService(IApplicationDbContext db, ICurrentUser currentUser, TimeProvider clock) : ITeamDirectoryService
{
    private static readonly IReadOnlyList<TicketStatus> Active = [TicketStatus.Open, TicketStatus.InProgress, TicketStatus.Pending];

    public async Task<IReadOnlyList<AgentDto>> ListAgentsAsync(CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        var rows = await (
                from u in db.Users
                where u.OrganizationId == orgId && u.IsActive
                join ur in db.UserRoles on u.Id equals ur.UserId
                join r in db.Roles on ur.RoleId equals r.Id
                where r.Name == Roles.BusinessAdmin || r.Name == Roles.SupportAgent
                select new
                {
                    u.Id,
                    Name = u.FirstName + " " + u.LastName,
                    u.Email,
                    u.AvatarUrl,
                    Role = r.Name!,
                    Status = db.AgentAvailability.Where(a => a.UserId == u.Id).Select(a => (AgentStatus?)a.Status).FirstOrDefault(),
                    ActiveTickets = db.Tickets.Count(t => t.AssignedAgentId == u.Id && Active.Contains(t.Status))
                })
            .ToListAsync(ct);

        return rows
            .Select(r => new AgentDto(r.Id, r.Name, r.Email, r.AvatarUrl, r.Role, r.Status ?? AgentStatus.Offline, r.ActiveTickets))
            .OrderBy(a => a.Status == AgentStatus.Online ? 0 : 1)
            .ThenBy(a => a.Name)
            .ToList();
    }

    public async Task<PagedResult<CustomerSummaryDto>> ListCustomersAsync(PageQuery query, CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        var customers = db.Users.AsNoTracking()
            .Where(u => u.OrganizationId == orgId &&
                        db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Roles.Customer)));

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            customers = customers.Where(u => u.Email!.Contains(term) || (u.FirstName + " " + u.LastName).Contains(term));
        }

        return await customers
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName)
            .Select(u => new CustomerSummaryDto(u.Id, u.FirstName + " " + u.LastName, u.Email, u.AvatarUrl,
                db.Tickets.Count(t => t.CustomerId == u.Id), u.CreatedAt))
            .ToPagedResultAsync(query, ct);
    }

    public async Task<AgentDto> SetMyAvailabilityAsync(SetAvailabilityRequest request, CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var availability = await db.AgentAvailability.FirstOrDefaultAsync(a => a.UserId == userId, ct);
        if (availability is null)
        {
            availability = new AgentAvailability { UserId = userId };
            db.AgentAvailability.Add(availability);
        }
        availability.Status = request.Status;
        availability.LastSeenAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);

        return (await ListAgentsAsync(ct)).First(a => a.Id == userId);
    }
}
