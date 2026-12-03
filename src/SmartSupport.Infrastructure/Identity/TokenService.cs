using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Entities;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Infrastructure.Identity;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "SmartSupport.API";
    public string Audience { get; set; } = "SmartSupport.Client";

    /// <summary>HMAC-SHA256 key, at least 32 bytes. Supply via the Jwt__SigningKey environment variable.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 14;

    public SymmetricSecurityKey CreateSigningKey() => new(Encoding.UTF8.GetBytes(SigningKey));

    public TokenValidationParameters CreateValidationParameters() => new()
    {
        ValidateIssuer = true,
        ValidIssuer = Issuer,
        ValidateAudience = true,
        ValidAudience = Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = CreateSigningKey(),
        ValidateLifetime = true,
        RequireExpirationTime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = CustomClaims.Name,
        RoleClaimType = CustomClaims.Role,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256]
    };
}

public sealed class TokenService(IOptions<JwtOptions> options, TimeProvider clock) : ITokenService
{
    private readonly JwtOptions _options = options.Value;
    private readonly JsonWebTokenHandler _handler = new();

    public TimeSpan AccessTokenLifetime => TimeSpan.FromMinutes(_options.AccessTokenMinutes);
    public TimeSpan RefreshTokenLifetime => TimeSpan.FromDays(_options.RefreshTokenDays);

    public AccessToken CreateAccessToken(ApplicationUser user, IEnumerable<string> roles, Guid sessionId)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.Add(AccessTokenLifetime);

        var claims = new List<Claim>
        {
            new(CustomClaims.Subject, user.Id.ToString()),
            new(CustomClaims.Email, user.Email ?? string.Empty),
            new(CustomClaims.Name, user.FullName),
            new(CustomClaims.SessionId, sessionId.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };

        // The tenant claim is the single source of truth for tenant isolation on every request.
        if (user.OrganizationId is { } orgId)
            claims.Add(new Claim(CustomClaims.OrganizationId, orgId.ToString()));

        claims.AddRange(roles.Select(r => new Claim(CustomClaims.Role, r)));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(_options.CreateSigningKey(), SecurityAlgorithms.HmacSha256)
        };

        return new AccessToken(_handler.CreateToken(descriptor), expires);
    }

    public string GenerateOpaqueToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(64));

    public string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
