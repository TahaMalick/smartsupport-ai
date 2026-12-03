using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartSupport.Application.Features.Invitations;
using SmartSupport.Application.Features.Users;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Controllers;

/// <summary>Users of the caller's organization. Business Admin only.</summary>
[Route("api/users")]
[Authorize(Policy = Policies.BusinessAdmin)]
public sealed class UsersController(IUserService users) : ApiControllerBase
{
    /// <summary>Sort by: name, email, createdAt (default), lastLoginAt.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<TeamMemberDto>>>> List([FromQuery] UserListQuery query, CancellationToken ct) =>
        Success(await users.ListAsync(query, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<TeamMemberDto>>> Get(Guid id, CancellationToken ct) =>
        Success(await users.GetAsync(id, ct));

    [HttpPut("{id:guid}/role")]
    public async Task<ActionResult<ApiResponse<TeamMemberDto>>> ChangeRole(Guid id, ChangeUserRoleRequest request, CancellationToken ct) =>
        Success(await users.ChangeRoleAsync(id, request, ct), "Role updated.");

    [HttpPost("{id:guid}/deactivate")]
    public async Task<ActionResult<ApiResponse<TeamMemberDto>>> Deactivate(Guid id, CancellationToken ct) =>
        Success(await users.SetActiveAsync(id, false, ct), "User deactivated.");

    [HttpPost("{id:guid}/activate")]
    public async Task<ActionResult<ApiResponse<TeamMemberDto>>> Activate(Guid id, CancellationToken ct) =>
        Success(await users.SetActiveAsync(id, true, ct), "User activated.");
}

/// <summary>Team invitations. Business Admin only (accepting is anonymous, see /api/auth).</summary>
[Route("api/invitations")]
[Authorize(Policy = Policies.BusinessAdmin)]
public sealed class InvitationsController(IInvitationService invitations) : ApiControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ApiResponse<InvitationDto>>> Create(CreateInvitationRequest request, CancellationToken ct) =>
        Success(await invitations.CreateAsync(request, ct), "Invitation sent.");

    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<InvitationDto>>>> List([FromQuery] InvitationListQuery query, CancellationToken ct) =>
        Success(await invitations.ListAsync(query, ct));

    [HttpPost("{id:guid}/resend")]
    public async Task<ActionResult<ApiResponse<InvitationDto>>> Resend(Guid id, CancellationToken ct) =>
        Success(await invitations.ResendAsync(id, ct), "Invitation resent.");

    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<ApiResponse>> Revoke(Guid id, CancellationToken ct)
    {
        await invitations.RevokeAsync(id, ct);
        return Success("Invitation revoked.");
    }
}
