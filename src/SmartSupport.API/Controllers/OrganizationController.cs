using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartSupport.Application.Features.Organizations;
using SmartSupport.Application.Features.Platform;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Controllers;

/// <summary>The caller's own organization. There is intentionally no organization id in these routes.</summary>
[Route("api/organization")]
[Authorize(Policy = Policies.TenantMember)]
public sealed class OrganizationController(IOrganizationService organizations) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<OrganizationDto>>> Get(CancellationToken ct) =>
        Success(await organizations.GetCurrentAsync(ct));

    /// <summary>Live dashboard figures (team, plan seats, tickets, conversations, documents, recent activity).</summary>
    [HttpGet("overview")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<OrganizationOverviewDto>>> Overview(CancellationToken ct) =>
        Success(await organizations.GetOverviewAsync(ct));

    [HttpPut]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<OrganizationDto>>> Update(UpdateOrganizationRequest request, CancellationToken ct) =>
        Success(await organizations.UpdateAsync(request, ct), "Organization updated.");

    [HttpPost("onboarding")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<OrganizationDto>>> CompleteOnboarding(CompleteOnboardingRequest request, CancellationToken ct) =>
        Success(await organizations.CompleteOnboardingAsync(request, ct), "Onboarding complete.");

    [HttpGet("settings")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<OrganizationSettingsDto>>> GetSettings(CancellationToken ct) =>
        Success(await organizations.GetSettingsAsync(ct));

    [HttpPut("settings")]
    [Authorize(Policy = Policies.BusinessAdmin)]
    public async Task<ActionResult<ApiResponse<OrganizationSettingsDto>>> UpdateSettings(UpdateOrganizationSettingsRequest request, CancellationToken ct) =>
        Success(await organizations.UpdateSettingsAsync(request, ct), "Settings saved.");
}

/// <summary>Anonymous endpoints used by the customer portal and public help center.</summary>
[Route("api/public")]
[AllowAnonymous]
public sealed class PublicController(IOrganizationService organizations, IPlatformService platform) : ApiControllerBase
{
    [HttpGet("organizations/{slug}")]
    public async Task<ActionResult<ApiResponse<PublicOrganizationDto>>> GetOrganization(string slug, CancellationToken ct) =>
        Success(await organizations.GetPublicAsync(slug, ct));

    [HttpGet("plans")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<PlanDto>>>> GetPlans(CancellationToken ct) =>
        Success(await platform.GetPlansAsync(ct));
}
