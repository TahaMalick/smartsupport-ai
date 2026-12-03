using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using SmartSupport.Domain.Entities;
using SmartSupport.Infrastructure.Identity;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Tests.Unit;

public sealed class TokenServiceTests
{
    private static readonly JwtOptions Options = new()
    {
        Issuer = "test-issuer",
        Audience = "test-audience",
        SigningKey = "unit-test-signing-key-0123456789abcdef",
        AccessTokenMinutes = 15,
        RefreshTokenDays = 14
    };

    private static TokenService Create(TimeProvider? clock = null) =>
        new(Microsoft.Extensions.Options.Options.Create(Options), clock ?? TimeProvider.System);

    private static ApplicationUser User(Guid? orgId) => new()
    {
        Email = "jane@acme.test", FirstName = "Jane", LastName = "Doe", OrganizationId = orgId
    };

    [Fact]
    public async Task Access_token_contains_identity_tenant_session_and_role_claims()
    {
        var orgId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var user = User(orgId);

        var token = Create().CreateAccessToken(user, [Roles.BusinessAdmin, Roles.SupportAgent], sessionId);
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, Options.CreateValidationParameters());

        Assert.True(result.IsValid, result.Exception?.Message);
        var identity = result.ClaimsIdentity;
        Assert.Equal(user.Id.ToString(), identity.FindFirst(CustomClaims.Subject)!.Value);
        Assert.Equal(orgId.ToString(), identity.FindFirst(CustomClaims.OrganizationId)!.Value);
        Assert.Equal(sessionId.ToString(), identity.FindFirst(CustomClaims.SessionId)!.Value);
        Assert.Equal("Jane Doe", identity.Name);
        Assert.Equal(
            new[] { Roles.BusinessAdmin, Roles.SupportAgent }.Order(),
            identity.FindAll(CustomClaims.Role).Select(c => c.Value).Order());
    }

    [Fact]
    public async Task Super_admin_token_has_no_tenant_claim()
    {
        var token = Create().CreateAccessToken(User(null), [Roles.SuperAdmin], Guid.NewGuid());
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, Options.CreateValidationParameters());

        Assert.True(result.IsValid);
        Assert.Null(result.ClaimsIdentity.FindFirst(CustomClaims.OrganizationId));
    }

    [Fact]
    public async Task Expired_token_is_rejected()
    {
        var past = new FixedTimeProvider(DateTimeOffset.UtcNow.AddHours(-2));
        var token = Create(past).CreateAccessToken(User(Guid.NewGuid()), [Roles.Customer], Guid.NewGuid());

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, Options.CreateValidationParameters());
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        var token = Create().CreateAccessToken(User(Guid.NewGuid()), [Roles.Customer], Guid.NewGuid());
        var otherKey = new JwtOptions
        {
            Issuer = Options.Issuer, Audience = Options.Audience,
            SigningKey = "a-completely-different-key-0123456789abcdef"
        };

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token.Token, otherKey.CreateValidationParameters());
        Assert.False(result.IsValid);
    }

    [Fact]
    public void Opaque_tokens_are_unique_url_safe_and_hashed_deterministically()
    {
        var service = Create();
        var tokens = Enumerable.Range(0, 100).Select(_ => service.GenerateOpaqueToken()).ToList();

        Assert.Equal(100, tokens.Distinct().Count());
        Assert.All(tokens, t => Assert.Matches("^[A-Za-z0-9_-]{80,}$", t));

        var hash = service.HashToken(tokens[0]);
        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, service.HashToken(tokens[0]));
        Assert.NotEqual(hash, service.HashToken(tokens[1]));
        Assert.DoesNotContain(tokens[0], hash);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
