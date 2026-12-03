using System.Net;
using SmartSupport.Application.Features.Auth;
using SmartSupport.Shared.Constants;
using SmartSupport.Tests.Infrastructure;

namespace SmartSupport.Tests.Integration;

public sealed class AuthFlowTests(SmartSupportApiFactory factory) : IClassFixture<SmartSupportApiFactory>
{
    [Fact]
    public async Task RegisterOrganization_creates_tenant_and_signs_in_as_business_admin()
    {
        var admin = await factory.RegisterOrganizationAsync();

        Assert.False(string.IsNullOrWhiteSpace(admin.Auth.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(admin.RefreshToken));
        Assert.NotNull(admin.OrganizationId);

        var profile = await (await admin.Client.GetAsync("/api/profile")).ReadDataAsync<UserDto>();
        Assert.Equal(admin.Email, profile.Email);
        Assert.Contains(Roles.BusinessAdmin, profile.Roles);
        Assert.False(profile.EmailConfirmed);
    }

    [Fact]
    public async Task RegisterOrganization_with_taken_slug_returns_409()
    {
        var first = await factory.RegisterOrganizationAsync();
        var response = await factory.CreateClient().PostJsonAsync("/api/auth/register-organization",
            new RegisterOrganizationRequest("Copycat", first.Auth.User.OrganizationSlug!, "Eve", "Copy",
                $"{Guid.NewGuid():N}@copy.test", SmartSupportApiFactory.Password));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Register_with_invalid_input_returns_400_with_field_errors()
    {
        var response = await factory.CreateClient().PostJsonAsync("/api/auth/register-organization",
            new RegisterOrganizationRequest("A", "Bad Slug!", "", "Last", "not-an-email", "weak"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.ReadApiAsync();
        Assert.False(body.Success);
        Assert.NotNull(body.Errors);
        Assert.Contains("organizationSlug", body.Errors!.Keys);
        Assert.Contains("password", body.Errors.Keys);
        Assert.Contains("email", body.Errors.Keys);
    }

    [Fact]
    public async Task Login_with_wrong_password_returns_401_and_correct_password_succeeds()
    {
        var admin = await factory.RegisterOrganizationAsync();

        var bad = await factory.CreateClient().PostJsonAsync("/api/auth/login", new LoginRequest(admin.Email, "Wrong!Passw0rd"));
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);

        var good = await factory.LoginAsync(admin.Email);
        Assert.Equal(admin.UserId, good.UserId);
    }

    [Fact]
    public async Task Unauthenticated_request_to_protected_endpoint_returns_401_envelope()
    {
        var response = await factory.CreateClient().GetAsync("/api/profile");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False((await response.ReadApiAsync()).Success);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_reuse_of_an_old_token_revokes_the_session()
    {
        var admin = await factory.RegisterOrganizationAsync();
        var original = admin.RefreshToken;

        // 1. Normal rotation via the httpOnly cookie.
        var rotated = await admin.Client.PostAsync("/api/auth/refresh", null);
        var rotatedAuth = await rotated.ReadDataAsync<AuthResponse>();
        var newRefresh = rotated.GetRefreshCookie();
        Assert.NotEqual(original, newRefresh);
        Assert.False(string.IsNullOrWhiteSpace(rotatedAuth.AccessToken));

        // 2. An attacker replays the stolen, already-rotated token.
        var attacker = factory.CreateClient();
        attacker.DefaultRequestHeaders.Add("X-Refresh-Token", original);
        var replay = await attacker.PostAsync("/api/auth/refresh", null);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        // 3. The whole session is now revoked: the legitimate newest token no longer works either...
        var legit = factory.CreateClient();
        legit.DefaultRequestHeaders.Add("X-Refresh-Token", newRefresh);
        Assert.Equal(HttpStatusCode.Unauthorized, (await legit.PostAsync("/api/auth/refresh", null)).StatusCode);

        // ...and neither does the access token issued for that session.
        var afterRevoke = factory.CreateClient();
        afterRevoke.UseBearer(rotatedAuth.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await afterRevoke.GetAsync("/api/profile")).StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_refresh_token_and_current_access_token()
    {
        var admin = await factory.RegisterOrganizationAsync();

        var logout = await admin.Client.PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.OK, logout.StatusCode);

        var refresh = factory.CreateClient();
        refresh.DefaultRequestHeaders.Add("X-Refresh-Token", admin.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await refresh.PostAsync("/api/auth/refresh", null)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.Client.GetAsync("/api/profile")).StatusCode);
    }

    [Fact]
    public async Task Sessions_can_be_listed_and_other_sessions_revoked()
    {
        var first = await factory.RegisterOrganizationAsync();
        var second = await factory.LoginAsync(first.Email);

        var sessions = await (await second.Client.GetAsync("/api/profile/sessions")).ReadDataAsync<List<SessionDto>>();
        Assert.Equal(2, sessions.Count);
        Assert.Single(sessions, s => s.IsCurrent);

        var revoke = await second.Client.PostAsync("/api/profile/sessions/revoke-others", null);
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await first.Client.GetAsync("/api/profile")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await second.Client.GetAsync("/api/profile")).StatusCode);
    }

    [Fact]
    public async Task Forgot_and_reset_password_flow_changes_the_password()
    {
        var admin = await factory.RegisterOrganizationAsync();
        const string newPassword = "N3w!Secure-pass";

        var forgot = await factory.CreateClient().PostJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequest(admin.Email));
        Assert.Equal(HttpStatusCode.OK, forgot.StatusCode);

        var link = factory.Emails.LatestLinkQuery(admin.Email, "Reset");
        var reset = await factory.CreateClient().PostJsonAsync("/api/auth/reset-password",
            new ResetPasswordRequest(link["email"], link["token"], newPassword));
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        var oldPassword = await factory.CreateClient().PostJsonAsync("/api/auth/login",
            new LoginRequest(admin.Email, SmartSupportApiFactory.Password));
        Assert.Equal(HttpStatusCode.Unauthorized, oldPassword.StatusCode);

        var relogin = await factory.LoginAsync(admin.Email, newPassword);
        Assert.Equal(admin.UserId, relogin.UserId);

        // Existing sessions were revoked by the reset.
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.Client.GetAsync("/api/profile")).StatusCode);
    }

    [Fact]
    public async Task Forgot_password_for_unknown_email_still_returns_200()
    {
        var response = await factory.CreateClient().PostJsonAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest($"{Guid.NewGuid():N}@nobody.test"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Email_verification_link_confirms_the_email()
    {
        var admin = await factory.RegisterOrganizationAsync();
        var link = factory.Emails.LatestLinkQuery(admin.Email, "Verify");

        var confirm = await factory.CreateClient().PostJsonAsync("/api/auth/confirm-email",
            new ConfirmEmailRequest(Guid.Parse(link["userId"]), link["token"]));
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        var profile = await (await admin.Client.GetAsync("/api/profile")).ReadDataAsync<UserDto>();
        Assert.True(profile.EmailConfirmed);
    }

    [Fact]
    public async Task Tampered_verification_token_is_rejected()
    {
        var admin = await factory.RegisterOrganizationAsync();
        var response = await factory.CreateClient().PostJsonAsync("/api/auth/confirm-email",
            new ConfirmEmailRequest(admin.UserId, "dGFtcGVyZWQ"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Customer_can_self_register_on_an_organization_portal()
    {
        var admin = await factory.RegisterOrganizationAsync();
        var customer = await factory.RegisterCustomerAsync(admin.Auth.User.OrganizationSlug!);

        Assert.Equal(admin.OrganizationId, customer.OrganizationId);
        Assert.Equal(new[] { Roles.Customer }, customer.Auth.User.Roles);
    }
}
