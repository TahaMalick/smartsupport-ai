using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using SmartSupport.Application.Features.Auth;
using SmartSupport.Shared.Results;

namespace SmartSupport.Tests.Infrastructure;

public static class ApiTestHelpers
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static Task<HttpResponseMessage> PostJsonAsync<T>(this HttpClient client, string url, T body) =>
        client.PostAsJsonAsync(url, body, Json);

    public static Task<HttpResponseMessage> PutJsonAsync<T>(this HttpClient client, string url, T body) =>
        client.PutAsJsonAsync(url, body, Json);

    public static async Task<ApiResponse<T>> ReadApiAsync<T>(this HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<T>>(Json);
        return body ?? throw new InvalidOperationException("Empty response body.");
    }

    public static async Task<ApiResponse> ReadApiAsync(this HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<ApiResponse>(Json)
        ?? throw new InvalidOperationException("Empty response body.");

    public static async Task<T> ReadDataAsync<T>(this HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected}, got {(int)response.StatusCode}: {raw}");
        var body = JsonSerializer.Deserialize<ApiResponse<T>>(raw, Json)!;
        Assert.True(body.Success);
        return body.Data!;
    }

    public static void UseBearer(this HttpClient client, string accessToken) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

    /// <summary>Extracts the raw refresh token from the Set-Cookie header of an auth response.</summary>
    public static string GetRefreshCookie(this HttpResponseMessage response)
    {
        var header = response.Headers.GetValues("Set-Cookie").First(h => h.StartsWith("ss_refresh=", StringComparison.Ordinal));
        return header["ss_refresh=".Length..header.IndexOf(';')];
    }

    public static string Unique(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..Math.Min(prefix.Length + 12, 40)];
}

/// <summary>A signed-in test user with its own HttpClient (own cookie jar) and bearer token.</summary>
public sealed record TestUser(HttpClient Client, AuthResponse Auth, string Email, string RefreshToken)
{
    public Guid UserId => Auth.User.Id;
    public Guid? OrganizationId => Auth.User.OrganizationId;
}

public static class Scenarios
{
    public static async Task<TestUser> RegisterOrganizationAsync(this SmartSupportApiFactory factory, string? slug = null)
    {
        slug ??= ApiTestHelpers.Unique("org-");
        var email = $"admin@{slug}.test";
        var client = factory.CreateClient();
        var response = await client.PostJsonAsync("/api/auth/register-organization", new RegisterOrganizationRequest(
            $"Org {slug}", slug, "Ada", "Admin", email, SmartSupportApiFactory.Password));

        var auth = await response.ReadDataAsync<AuthResponse>();
        client.UseBearer(auth.AccessToken);
        return new TestUser(client, auth, email, response.GetRefreshCookie());
    }

    public static async Task<TestUser> LoginAsync(this SmartSupportApiFactory factory, string email, string? password = null)
    {
        var client = factory.CreateClient();
        var response = await client.PostJsonAsync("/api/auth/login",
            new LoginRequest(email, password ?? SmartSupportApiFactory.Password));
        var auth = await response.ReadDataAsync<AuthResponse>();
        client.UseBearer(auth.AccessToken);
        return new TestUser(client, auth, email, response.GetRefreshCookie());
    }

    public static async Task<TestUser> RegisterCustomerAsync(this SmartSupportApiFactory factory, string orgSlug)
    {
        var email = $"{ApiTestHelpers.Unique("cust-")}@customer.test";
        var client = factory.CreateClient();
        var response = await client.PostJsonAsync("/api/auth/register-customer", new RegisterCustomerRequest(
            orgSlug, "Casey", "Customer", email, SmartSupportApiFactory.Password));
        var auth = await response.ReadDataAsync<AuthResponse>();
        client.UseBearer(auth.AccessToken);
        return new TestUser(client, auth, email, response.GetRefreshCookie());
    }

    /// <summary>Admin invites a team member; the invitee follows the emailed link and signs up.</summary>
    public static async Task<TestUser> InviteAndAcceptAsync(this SmartSupportApiFactory factory, TestUser admin, string role)
    {
        var email = $"{ApiTestHelpers.Unique("agent-")}@team.test";
        var invite = await admin.Client.PostJsonAsync("/api/invitations",
            new Application.Features.Invitations.CreateInvitationRequest(email, role));
        await invite.ReadDataAsync<Application.Features.Invitations.InvitationDto>();

        var token = factory.Emails.LatestLinkQuery(email, "invited")["token"];
        var client = factory.CreateClient();
        var accept = await client.PostJsonAsync("/api/auth/accept-invitation",
            new Application.Features.Invitations.AcceptInvitationRequest(token, "Alex", "Agent", SmartSupportApiFactory.Password));
        var auth = await accept.ReadDataAsync<AuthResponse>();
        client.UseBearer(auth.AccessToken);
        return new TestUser(client, auth, email, accept.GetRefreshCookie());
    }
}
