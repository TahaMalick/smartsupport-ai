using System.Net;
using SmartSupport.Application.Features.Invitations;
using SmartSupport.Application.Features.Organizations;
using SmartSupport.Application.Features.Platform;
using SmartSupport.Application.Features.Users;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;
using SmartSupport.Tests.Infrastructure;

namespace SmartSupport.Tests.Integration;

/// <summary>
/// Proves through the public HTTP API that one organization can never read or change another
/// organization's data, and that role-based access control is enforced.
/// </summary>
public sealed class TenantIsolationApiTests(SmartSupportApiFactory factory) : IClassFixture<SmartSupportApiFactory>
{
    [Fact]
    public async Task User_list_only_contains_members_of_the_callers_organization()
    {
        var acme = await factory.RegisterOrganizationAsync();
        var globex = await factory.RegisterOrganizationAsync();
        var acmeAgent = await factory.InviteAndAcceptAsync(acme, Roles.SupportAgent);

        var acmeUsers = await (await acme.Client.GetAsync("/api/users?pageSize=100")).ReadDataAsync<PagedResult<TeamMemberDto>>();
        var globexUsers = await (await globex.Client.GetAsync("/api/users?pageSize=100")).ReadDataAsync<PagedResult<TeamMemberDto>>();

        Assert.Contains(acmeUsers.Items, u => u.Id == acmeAgent.UserId);
        Assert.DoesNotContain(globexUsers.Items, u => u.Id == acmeAgent.UserId || u.Id == acme.UserId);
        Assert.Single(globexUsers.Items); // only Globex's own admin
    }

    [Fact]
    public async Task Another_tenants_user_cannot_be_read_or_modified()
    {
        var acme = await factory.RegisterOrganizationAsync();
        var globex = await factory.RegisterOrganizationAsync();
        var acmeAgent = await factory.InviteAndAcceptAsync(acme, Roles.SupportAgent);

        Assert.Equal(HttpStatusCode.NotFound, (await globex.Client.GetAsync($"/api/users/{acmeAgent.UserId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await globex.Client.PutJsonAsync(
            $"/api/users/{acmeAgent.UserId}/role", new ChangeUserRoleRequest(Roles.BusinessAdmin))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await globex.Client.PostAsync(
            $"/api/users/{acmeAgent.UserId}/deactivate", null)).StatusCode);

        // The Acme agent is untouched and can still work.
        Assert.Equal(HttpStatusCode.OK, (await acmeAgent.Client.GetAsync("/api/profile")).StatusCode);
    }

    [Fact]
    public async Task Another_tenants_invitations_are_invisible_and_cannot_be_revoked()
    {
        var acme = await factory.RegisterOrganizationAsync();
        var globex = await factory.RegisterOrganizationAsync();

        var invitation = await (await acme.Client.PostJsonAsync("/api/invitations",
                new CreateInvitationRequest($"{Guid.NewGuid():N}@team.test", Roles.SupportAgent)))
            .ReadDataAsync<InvitationDto>();

        var globexInvites = await (await globex.Client.GetAsync("/api/invitations")).ReadDataAsync<PagedResult<InvitationDto>>();
        Assert.DoesNotContain(globexInvites.Items, i => i.Id == invitation.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await globex.Client.DeleteAsync($"/api/invitations/{invitation.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await globex.Client.PostAsync($"/api/invitations/{invitation.Id}/resend", null)).StatusCode);
    }

    [Fact]
    public async Task Organization_endpoint_always_returns_the_tenant_from_the_token()
    {
        var acme = await factory.RegisterOrganizationAsync();
        var globex = await factory.RegisterOrganizationAsync();

        var acmeOrg = await (await acme.Client.GetAsync("/api/organization")).ReadDataAsync<OrganizationDto>();
        var globexOrg = await (await globex.Client.GetAsync("/api/organization")).ReadDataAsync<OrganizationDto>();

        Assert.Equal(acme.OrganizationId, acmeOrg.Id);
        Assert.Equal(globex.OrganizationId, globexOrg.Id);
        Assert.Equal("Free", acmeOrg.Subscription!.PlanName);
    }

    [Fact]
    public async Task Customer_cannot_use_admin_endpoints()
    {
        var acme = await factory.RegisterOrganizationAsync();
        var customer = await factory.RegisterCustomerAsync(acme.Auth.User.OrganizationSlug!);

        Assert.Equal(HttpStatusCode.Forbidden, (await customer.Client.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.Client.GetAsync("/api/organization/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.Client.PostJsonAsync("/api/invitations",
            new CreateInvitationRequest("x@y.test", Roles.SupportAgent))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await customer.Client.GetAsync("/api/profile")).StatusCode);
    }

    [Fact]
    public async Task Agent_can_read_settings_but_cannot_manage_team_or_settings()
    {
        var acme = await factory.RegisterOrganizationAsync();
        var agent = await factory.InviteAndAcceptAsync(acme, Roles.SupportAgent);

        Assert.Equal(HttpStatusCode.OK, (await agent.Client.GetAsync("/api/organization/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.Client.GetAsync("/api/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agent.Client.PostJsonAsync("/api/invitations",
            new CreateInvitationRequest("x@y.test", Roles.SupportAgent))).StatusCode);
    }

    [Fact]
    public async Task Free_plan_agent_limit_is_enforced_on_invitations()
    {
        var acme = await factory.RegisterOrganizationAsync(); // Free plan: 2 staff seats, admin uses one

        var first = await acme.Client.PostJsonAsync("/api/invitations",
            new CreateInvitationRequest($"{Guid.NewGuid():N}@team.test", Roles.SupportAgent));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await acme.Client.PostJsonAsync("/api/invitations",
            new CreateInvitationRequest($"{Guid.NewGuid():N}@team.test", Roles.SupportAgent));
        Assert.Equal(HttpStatusCode.Forbidden, second.StatusCode);
    }

    [Fact]
    public async Task Only_super_admin_can_use_platform_endpoints()
    {
        var acme = await factory.RegisterOrganizationAsync();
        var globex = await factory.RegisterOrganizationAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await acme.Client.GetAsync("/api/platform/stats")).StatusCode);

        var root = await factory.LoginAsync(SmartSupportApiFactory.SuperAdminEmail);
        var orgs = await (await root.Client.GetAsync("/api/platform/organizations?pageSize=100"))
            .ReadDataAsync<PagedResult<PlatformOrganizationDto>>();

        Assert.Contains(orgs.Items, o => o.Id == acme.OrganizationId);
        Assert.Contains(orgs.Items, o => o.Id == globex.OrganizationId);
        Assert.All(orgs.Items.Where(o => o.Id == acme.OrganizationId), o => Assert.Equal(1, o.UserCount));
    }

    [Fact]
    public async Task Suspending_an_organization_signs_out_its_users_and_blocks_login()
    {
        var acme = await factory.RegisterOrganizationAsync();
        var root = await factory.LoginAsync(SmartSupportApiFactory.SuperAdminEmail);

        var suspend = await root.Client.PutJsonAsync($"/api/platform/organizations/{acme.OrganizationId}/status",
            new SetOrganizationStatusRequest(OrganizationStatus.Suspended, "Test"));
        Assert.Equal(HttpStatusCode.OK, suspend.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await acme.Client.GetAsync("/api/profile")).StatusCode);
        var login = await factory.CreateClient().PostJsonAsync("/api/auth/login",
            new Application.Features.Auth.LoginRequest(acme.Email, SmartSupportApiFactory.Password));
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
    }

    [Fact]
    public async Task Role_change_takes_effect_immediately_by_revoking_sessions()
    {
        var acme = await factory.RegisterOrganizationAsync();
        var agent = await factory.InviteAndAcceptAsync(acme, Roles.SupportAgent);

        var change = await acme.Client.PutJsonAsync($"/api/users/{agent.UserId}/role", new ChangeUserRoleRequest(Roles.Customer));
        var updated = await change.ReadDataAsync<TeamMemberDto>();
        Assert.Equal(new[] { Roles.Customer }, updated.Roles);

        Assert.Equal(HttpStatusCode.Unauthorized, (await agent.Client.GetAsync("/api/organization/settings")).StatusCode);
    }

    [Fact]
    public async Task Dashboard_overview_reflects_only_the_callers_organization()
    {
        var acme = await factory.RegisterOrganizationAsync();
        var globex = await factory.RegisterOrganizationAsync();
        await factory.InviteAndAcceptAsync(acme, Roles.SupportAgent);
        await factory.RegisterCustomerAsync(acme.Auth.User.OrganizationSlug!);

        var acmeOverview = await (await acme.Client.GetAsync("/api/organization/overview")).ReadDataAsync<OrganizationOverviewDto>();
        var globexOverview = await (await globex.Client.GetAsync("/api/organization/overview")).ReadDataAsync<OrganizationOverviewDto>();

        Assert.Equal(3, acmeOverview.TotalMembers);
        Assert.Equal(2, acmeOverview.StaffSeatsUsed);
        Assert.Equal(2, acmeOverview.MaxAgents);
        Assert.NotEmpty(acmeOverview.RecentActivity);

        Assert.Equal(1, globexOverview.TotalMembers);
        Assert.DoesNotContain(globexOverview.RecentActivity, a => a.Action == "invitation.accepted");
    }
}
