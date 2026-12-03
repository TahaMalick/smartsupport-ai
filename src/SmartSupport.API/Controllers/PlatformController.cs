using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartSupport.Application.Features.Platform;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Controllers;

/// <summary>Platform administration. Super Admin only.</summary>
[Route("api/platform")]
[Authorize(Policy = Policies.SuperAdmin)]
public sealed class PlatformController(IPlatformService platform) : ApiControllerBase
{
    [HttpGet("stats")]
    public async Task<ActionResult<ApiResponse<PlatformStatsDto>>> Stats(CancellationToken ct) =>
        Success(await platform.GetStatsAsync(ct));

    [HttpGet("organizations")]
    public async Task<ActionResult<ApiResponse<PagedResult<PlatformOrganizationDto>>>> Organizations(
        [FromQuery] OrganizationListQuery query, CancellationToken ct) =>
        Success(await platform.ListOrganizationsAsync(query, ct));

    [HttpGet("organizations/{id:guid}")]
    public async Task<ActionResult<ApiResponse<PlatformOrganizationDto>>> Organization(Guid id, CancellationToken ct) =>
        Success(await platform.GetOrganizationAsync(id, ct));

    /// <summary>Suspend or re-activate a tenant. Suspending signs out all of its users.</summary>
    [HttpPut("organizations/{id:guid}/status")]
    public async Task<ActionResult<ApiResponse<PlatformOrganizationDto>>> SetStatus(
        Guid id, SetOrganizationStatusRequest request, CancellationToken ct) =>
        Success(await platform.SetOrganizationStatusAsync(id, request, ct), "Organization status updated.");
}
