using SmartSupport.Application.Features.Auth;
using SmartSupport.Application.Features.Invitations;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.Tests.Unit;

public sealed class ValidatorTests
{
    private static RegisterOrganizationRequest Valid() =>
        new("Acme Cloud", "acme-cloud", "Olivia", "Bennett", "olivia@acme.test", "Str0ng!Pass");

    [Fact]
    public void Valid_registration_passes()
    {
        Assert.True(new RegisterOrganizationRequestValidator().Validate(Valid()).IsValid);
    }

    [Theory]
    [InlineData("short1!")]         // too short
    [InlineData("alllowercase1!")]  // no uppercase
    [InlineData("ALLUPPERCASE1!")]  // no lowercase
    [InlineData("NoDigitsHere!")]   // no digit
    [InlineData("NoSpecial123")]    // no special character
    public void Weak_passwords_are_rejected(string password)
    {
        var result = new RegisterOrganizationRequestValidator().Validate(Valid() with { Password = password });
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(RegisterOrganizationRequest.Password));
    }

    [Theory]
    [InlineData("Acme")]       // uppercase
    [InlineData("ac")]         // too short
    [InlineData("-acme")]      // leading hyphen
    [InlineData("acme_cloud")] // underscore
    [InlineData("api")]        // reserved
    [InlineData("admin")]      // reserved
    public void Invalid_or_reserved_slugs_are_rejected(string slug)
    {
        var result = new RegisterOrganizationRequestValidator().Validate(Valid() with { OrganizationSlug = slug });
        Assert.Contains(result.Errors, e => e.PropertyName == nameof(RegisterOrganizationRequest.OrganizationSlug));
    }

    [Theory]
    [InlineData(Roles.SupportAgent, true)]
    [InlineData(Roles.BusinessAdmin, true)]
    [InlineData(Roles.Customer, false)]
    [InlineData(Roles.SuperAdmin, false)]
    public void Invitations_are_limited_to_staff_roles(string role, bool valid)
    {
        var result = new CreateInvitationRequestValidator().Validate(new CreateInvitationRequest("a@b.test", role));
        Assert.Equal(valid, result.IsValid);
    }
}

public sealed class DomainTests
{
    [Fact]
    public void Refresh_token_lifecycle()
    {
        var now = DateTime.UtcNow;
        var token = new RefreshToken { CreatedAt = now, ExpiresAt = now.AddDays(1) };

        Assert.True(token.IsActive(now));
        Assert.False(token.IsActive(now.AddDays(2)));

        token.Revoke(now, "Rotated", "next-hash");
        Assert.False(token.IsActive(now));
        Assert.Equal("next-hash", token.ReplacedByTokenHash);

        // Revoking twice keeps the original reason (first revocation wins).
        token.Revoke(now.AddMinutes(1), "Logout");
        Assert.Equal("Rotated", token.RevokedReason);
    }

    [Fact]
    public void Invitation_is_usable_only_while_pending_and_unexpired()
    {
        var now = DateTime.UtcNow;
        var invitation = new Invitation { ExpiresAt = now.AddDays(1) };

        Assert.True(invitation.IsUsable(now));
        Assert.False(invitation.IsUsable(now.AddDays(2)));
        invitation.Status = InvitationStatus.Accepted;
        Assert.False(invitation.IsUsable(now));
    }

    [Fact]
    public void Page_query_clamps_out_of_range_values()
    {
        var query = new PageQuery { Page = -5, PageSize = 10_000 };
        Assert.Equal(1, query.Page);
        Assert.Equal(PageQuery.MaxPageSize, query.PageSize);
        Assert.True(query.IsDescending);
    }
}
