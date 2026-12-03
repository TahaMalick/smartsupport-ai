using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Email;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Identity;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;

namespace SmartSupport.Application.Features.Auth;

public interface IAuthService
{
    Task<AuthResult> RegisterOrganizationAsync(RegisterOrganizationRequest request, CancellationToken ct = default);
    Task<AuthResult> RegisterCustomerAsync(RegisterCustomerRequest request, CancellationToken ct = default);
    Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken ct = default);
    Task<AuthResult> RefreshAsync(string? refreshToken, CancellationToken ct = default);
    Task LogoutAsync(string? refreshToken, CancellationToken ct = default);

    Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default);
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default);
    Task ConfirmEmailAsync(ConfirmEmailRequest request, CancellationToken ct = default);
    Task ResendEmailConfirmationAsync(CancellationToken ct = default);

    Task<IReadOnlyList<SessionDto>> GetSessionsAsync(CancellationToken ct = default);
    Task RevokeSessionAsync(Guid sessionId, CancellationToken ct = default);
    Task RevokeOtherSessionsAsync(CancellationToken ct = default);

    /// <summary>Starts a new session (refresh-token family) for an already-authenticated user.</summary>
    Task<AuthResult> SignInAsync(ApplicationUser user, CancellationToken ct = default);

    Task RevokeAllSessionsForUserAsync(Guid userId, string reason, Guid? exceptSessionId = null, CancellationToken ct = default);

    Task<UserDto> BuildUserDtoAsync(ApplicationUser user, CancellationToken ct = default);
}

internal sealed class AuthService(
    IApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    ITokenService tokens,
    ISessionRevocationStore revocations,
    IEmailSender emailSender,
    IAuditService audit,
    ICurrentUser currentUser,
    IOptions<AppOptions> appOptions,
    TimeProvider clock,
    ILogger<AuthService> logger) : IAuthService
{
    private const string InvalidCredentials = "Invalid email or password.";
    private readonly AppOptions _app = appOptions.Value;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ---------------------------------------------------------------- registration

    public async Task<AuthResult> RegisterOrganizationAsync(RegisterOrganizationRequest request, CancellationToken ct = default)
    {
        var slug = request.OrganizationSlug.Trim().ToLowerInvariant();

        if (await db.Organizations.IgnoreQueryFilters().AnyAsync(o => o.Slug == slug, ct))
            throw new ConflictException("That organization URL is already taken.");

        await EnsureEmailAvailableAsync(request.Email, ct);

        var freePlan = await db.Plans.FirstOrDefaultAsync(p => p.Tier == PlanTier.Free && p.IsActive, ct)
                       ?? throw new InvalidOperationException("The Free plan has not been seeded.");

        ApplicationUser admin = null!;
        var now = Now;
        var strategy = db.Database.CreateExecutionStrategy();

        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);

            var org = new Organization { Name = request.OrganizationName.Trim(), Slug = slug };
            db.Organizations.Add(org);
            db.OrganizationSettings.Add(new OrganizationSettings { OrganizationId = org.Id, SupportEmail = request.Email.Trim() });
            db.Subscriptions.Add(new Subscription
            {
                OrganizationId = org.Id,
                PlanId = freePlan.Id,
                Status = SubscriptionStatus.Active,
                CurrentPeriodStart = now,
                CurrentPeriodEnd = now.AddMonths(1)
            });
            db.SlaPolicies.AddRange(DefaultSlaPolicies(org.Id));
            db.TicketCounters.Add(new TicketCounter { OrganizationId = org.Id, LastNumber = 0 });
            await db.SaveChangesAsync(ct);

            admin = NewUser(org.Id, request.FirstName, request.LastName, request.Email);
            await CreateUserAsync(admin, request.Password, Roles.BusinessAdmin);

            audit.Record("organization.registered", nameof(Organization), org.Id.ToString(),
                new { slug }, org.Id, admin.Id);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });

        await SendEmailConfirmationAsync(admin, ct);
        return await SignInAsync(admin, ct);
    }

    public async Task<AuthResult> RegisterCustomerAsync(RegisterCustomerRequest request, CancellationToken ct = default)
    {
        var slug = request.OrganizationSlug.Trim().ToLowerInvariant();
        var org = await db.Organizations
            .Include(o => o.Settings)
            .FirstOrDefaultAsync(o => o.Slug == slug && o.Status == OrganizationStatus.Active, ct)
            ?? throw new NotFoundException("Support portal not found.");

        if (org.Settings is { CustomerSignupEnabled: false })
            throw new ForbiddenException("This organization does not allow customer sign-up.");

        await EnsureEmailAvailableAsync(request.Email, ct);

        var customer = NewUser(org.Id, request.FirstName, request.LastName, request.Email);
        await CreateUserAsync(customer, request.Password, Roles.Customer);
        audit.Record("customer.registered", nameof(ApplicationUser), customer.Id.ToString(), null, org.Id, customer.Id);
        await db.SaveChangesAsync(ct);

        await SendEmailConfirmationAsync(customer, ct);
        return await SignInAsync(customer, ct);
    }

    // ---------------------------------------------------------------- login / refresh / logout

    public async Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null)
            throw new UnauthorizedException(InvalidCredentials);

        if (await userManager.IsLockedOutAsync(user))
            throw new UnauthorizedException("Your account is temporarily locked after several failed attempts. Try again later.");

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            audit.Record("auth.login_failed", nameof(ApplicationUser), user.Id.ToString(), null, user.OrganizationId, user.Id);
            await userManager.AccessFailedAsync(user); // persists the audit entry as well
            throw new UnauthorizedException(InvalidCredentials);
        }

        await EnsureCanSignInAsync(user, ct);

        if (_app.RequireConfirmedEmail && !user.EmailConfirmed)
            throw new ForbiddenException("Please verify your email address before signing in.");

        await userManager.ResetAccessFailedCountAsync(user);
        user.LastLoginAt = Now;
        audit.Record("auth.login", nameof(ApplicationUser), user.Id.ToString(), null, user.OrganizationId, user.Id);

        return await SignInAsync(user, ct);
    }

    public async Task<AuthResult> RefreshAsync(string? refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new UnauthorizedException("Refresh token is missing.");

        var now = Now;
        var hash = tokens.HashToken(refreshToken);
        var existing = await db.RefreshTokens.AsNoTracking()
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (existing?.User is null)
            throw new UnauthorizedException("Invalid refresh token.");

        if (existing.IsRevoked)
        {
            if (existing.ReplacedByTokenHash is not null)
                await HandleTokenReuseAsync(existing, ct);
            throw new UnauthorizedException("Your session has ended. Please sign in again.");
        }

        if (existing.IsExpired(now))
            throw new UnauthorizedException("Your session has expired. Please sign in again.");

        var user = existing.User;
        try
        {
            await EnsureCanSignInAsync(user, ct);
        }
        catch (AppException)
        {
            await RevokeFamilyAsync(existing.FamilyId, "Account no longer allowed to sign in", ct);
            throw;
        }

        var newRaw = tokens.GenerateOpaqueToken();
        var newHash = tokens.HashToken(newRaw);

        // Atomic compare-and-set: only one concurrent request can rotate a given token.
        var rotated = await db.RefreshTokens
            .Where(t => t.Id == existing.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, now)
                .SetProperty(t => t.RevokedReason, "Rotated")
                .SetProperty(t => t.ReplacedByTokenHash, newHash)
                .SetProperty(t => t.LastUsedAt, now), ct);

        if (rotated == 0)
        {
            await HandleTokenReuseAsync(existing, ct);
            throw new UnauthorizedException("Your session has ended. Please sign in again.");
        }

        var next = NewRefreshToken(user, existing.FamilyId, newHash, now);
        db.RefreshTokens.Add(next);
        await db.SaveChangesAsync(ct);

        return await BuildAuthResultAsync(user, existing.FamilyId, newRaw, next.ExpiresAt, ct);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var hash = tokens.HashToken(refreshToken);
            var familyId = await db.RefreshTokens
                .Where(t => t.TokenHash == hash)
                .Select(t => (Guid?)t.FamilyId)
                .FirstOrDefaultAsync(ct);
            if (familyId is { } f) await RevokeFamilyAsync(f, "Logout", ct);
        }

        if (currentUser.SessionId is { } sid)
            await RevokeFamilyAsync(sid, "Logout", ct);
    }

    // ---------------------------------------------------------------- password & email

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct = default)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive)
        {
            // Same response either way so the endpoint cannot be used to discover accounts.
            logger.LogInformation("Password reset requested for unknown or inactive account");
            return;
        }

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var link = $"{_app.FrontendBaseUrl.TrimEnd('/')}/reset-password" +
                   $"?email={Uri.EscapeDataString(user.Email!)}&token={TokenEncoding.Encode(token)}";

        await emailSender.SendAsync(EmailTemplates.PasswordReset(user.Email!, user.FirstName, link, _app.Name), ct);
        audit.Record("auth.password_reset_requested", nameof(ApplicationUser), user.Id.ToString(), null, user.OrganizationId, user.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim())
                   ?? throw new BadRequestException("The link is invalid or has expired.");

        var result = await userManager.ResetPasswordAsync(user, TokenEncoding.Decode(request.Token), request.NewPassword);
        result.ThrowIfFailed();

        // A reset proves control of the mailbox; an unlocked, confirmed account follows.
        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await userManager.UpdateAsync(user);
        }
        await userManager.SetLockoutEndDateAsync(user, null);

        await RevokeAllSessionsForUserAsync(user.Id, "Password reset", null, ct);
        audit.Record("auth.password_reset", nameof(ApplicationUser), user.Id.ToString(), null, user.OrganizationId, user.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task ConfirmEmailAsync(ConfirmEmailRequest request, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(request.UserId.ToString())
                   ?? throw new BadRequestException("The link is invalid or has expired.");
        if (user.EmailConfirmed) return;

        var result = await userManager.ConfirmEmailAsync(user, TokenEncoding.Decode(request.Token));
        result.ThrowIfFailed();
        audit.Record("auth.email_confirmed", nameof(ApplicationUser), user.Id.ToString(), null, user.OrganizationId, user.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task ResendEmailConfirmationAsync(CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(currentUser.RequireUserId().ToString())
                   ?? throw new UnauthorizedException();
        if (user.EmailConfirmed)
            throw new BadRequestException("Your email address is already verified.");
        await SendEmailConfirmationAsync(user, ct);
    }

    // ---------------------------------------------------------------- sessions

    public async Task<IReadOnlyList<SessionDto>> GetSessionsAsync(CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var now = Now;
        var current = currentUser.SessionId;

        var active = await db.RefreshTokens.AsNoTracking()
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync(ct);

        // Each family has at most one active token; the family id is the public session id.
        return active
            .GroupBy(t => t.FamilyId)
            .Select(g => g.First())
            .Select(t => new SessionDto(t.FamilyId, t.CreatedByIp, t.UserAgent, t.CreatedAt, t.LastUsedAt,
                t.ExpiresAt, t.FamilyId == current))
            .ToList();
    }

    public async Task RevokeSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var owned = await db.RefreshTokens.AnyAsync(t => t.FamilyId == sessionId && t.UserId == userId, ct);
        if (!owned) throw NotFoundException.For("Session", sessionId);

        await RevokeFamilyAsync(sessionId, "Revoked by user", ct);
    }

    public Task RevokeOtherSessionsAsync(CancellationToken ct = default) =>
        RevokeAllSessionsForUserAsync(currentUser.RequireUserId(), "Revoked by user", currentUser.SessionId, ct);

    public async Task RevokeAllSessionsForUserAsync(Guid userId, string reason, Guid? exceptSessionId = null, CancellationToken ct = default)
    {
        var now = Now;
        var families = await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.FamilyId != exceptSessionId)
            .Select(t => t.FamilyId)
            .Distinct()
            .ToListAsync(ct);

        if (families.Count == 0) return;

        await db.RefreshTokens
            .Where(t => families.Contains(t.FamilyId) && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, now)
                .SetProperty(t => t.RevokedReason, reason), ct);

        foreach (var family in families)
            await revocations.RevokeAsync(family, ct);
    }

    // ---------------------------------------------------------------- token issuing

    public async Task<AuthResult> SignInAsync(ApplicationUser user, CancellationToken ct = default)
    {
        var now = Now;
        var familyId = Guid.CreateVersion7();
        var raw = tokens.GenerateOpaqueToken();
        var refresh = NewRefreshToken(user, familyId, tokens.HashToken(raw), now);

        db.RefreshTokens.Add(refresh);
        await db.SaveChangesAsync(ct);

        return await BuildAuthResultAsync(user, familyId, raw, refresh.ExpiresAt, ct);
    }

    public async Task<UserDto> BuildUserDtoAsync(ApplicationUser user, CancellationToken ct = default)
    {
        var roles = await userManager.GetRolesAsync(user);
        return await BuildUserDtoAsync(user, roles.ToList(), ct);
    }

    private async Task<AuthResult> BuildAuthResultAsync(ApplicationUser user, Guid familyId, string rawRefresh,
        DateTime refreshExpiresAt, CancellationToken ct)
    {
        var roles = (await userManager.GetRolesAsync(user)).ToList();
        var access = tokens.CreateAccessToken(user, roles, familyId);
        var dto = await BuildUserDtoAsync(user, roles, ct);
        return new AuthResult(new AuthResponse(access.Token, access.ExpiresAt, dto), rawRefresh, refreshExpiresAt);
    }

    private async Task<UserDto> BuildUserDtoAsync(ApplicationUser user, IReadOnlyList<string> roles, CancellationToken ct)
    {
        Organization? org = null;
        if (user.OrganizationId is { } orgId)
            org = await db.Organizations.AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(o => o.Id == orgId, ct);

        return new UserDto(user.Id, user.Email!, user.FirstName, user.LastName, user.FullName, user.AvatarUrl,
            user.JobTitle, user.TimeZone, user.EmailConfirmed, roles, user.OrganizationId, org?.Name, org?.Slug,
            org?.OnboardingCompletedAt is not null);
    }

    private RefreshToken NewRefreshToken(ApplicationUser user, Guid familyId, string hash, DateTime now) => new()
    {
        UserId = user.Id,
        OrganizationId = user.OrganizationId,
        FamilyId = familyId,
        TokenHash = hash,
        CreatedAt = now,
        ExpiresAt = now.Add(tokens.RefreshTokenLifetime),
        CreatedByIp = currentUser.IpAddress,
        UserAgent = Truncate(currentUser.UserAgent, 512)
    };

    // ---------------------------------------------------------------- helpers

    private async Task HandleTokenReuseAsync(RefreshToken token, CancellationToken ct)
    {
        logger.LogWarning("Refresh token reuse detected for user {UserId}, session {SessionId}; revoking session",
            token.UserId, token.FamilyId);
        await RevokeFamilyAsync(token.FamilyId, "Refresh token reuse detected", ct);
        audit.Record("auth.refresh_token_reuse", nameof(RefreshToken), token.FamilyId.ToString(), null,
            token.OrganizationId, token.UserId);
        await db.SaveChangesAsync(ct);
    }

    private async Task RevokeFamilyAsync(Guid familyId, string reason, CancellationToken ct)
    {
        var now = Now;
        await db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, now)
                .SetProperty(t => t.RevokedReason, reason), ct);
        await revocations.RevokeAsync(familyId, ct);
    }

    private async Task EnsureCanSignInAsync(ApplicationUser user, CancellationToken ct)
    {
        if (!user.IsActive || user.IsDeleted)
            throw new ForbiddenException("This account has been deactivated. Contact your administrator.");

        if (user.OrganizationId is { } orgId)
        {
            var status = await db.Organizations.IgnoreQueryFilters()
                .Where(o => o.Id == orgId && !o.IsDeleted)
                .Select(o => (OrganizationStatus?)o.Status)
                .FirstOrDefaultAsync(ct);
            if (status != OrganizationStatus.Active)
                throw new ForbiddenException("Your organization's account is suspended. Contact support.");
        }
    }

    private async Task EnsureEmailAvailableAsync(string email, CancellationToken ct)
    {
        var normalized = userManager.NormalizeEmail(email.Trim());
        // Global check (ignores tenant + soft-delete filters): emails are unique platform-wide.
        if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.NormalizedEmail == normalized, ct))
            throw new ConflictException("An account with this email already exists.");
    }

    private static ApplicationUser NewUser(Guid organizationId, string firstName, string lastName, string email) => new()
    {
        OrganizationId = organizationId,
        FirstName = firstName.Trim(),
        LastName = lastName.Trim(),
        Email = email.Trim(),
        UserName = email.Trim()
    };

    private async Task CreateUserAsync(ApplicationUser user, string password, string role)
    {
        (await userManager.CreateAsync(user, password)).ThrowIfFailed();
        (await userManager.AddToRoleAsync(user, role)).ThrowIfFailed();
    }

    private async Task SendEmailConfirmationAsync(ApplicationUser user, CancellationToken ct)
    {
        try
        {
            var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
            var link = $"{_app.FrontendBaseUrl.TrimEnd('/')}/verify-email?userId={user.Id}&token={TokenEncoding.Encode(token)}";
            await emailSender.SendAsync(EmailTemplates.VerifyEmail(user.Email!, user.FirstName, link, _app.Name), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Registration must not fail because the mail provider is down; the user can resend.
            logger.LogError(ex, "Failed to send verification email to user {UserId}", user.Id);
        }
    }

    private static IEnumerable<SlaPolicy> DefaultSlaPolicies(Guid organizationId) =>
    [
        new() { OrganizationId = organizationId, Priority = TicketPriority.Urgent, FirstResponseMinutes = 60, ResolutionMinutes = 4 * 60 },
        new() { OrganizationId = organizationId, Priority = TicketPriority.High, FirstResponseMinutes = 4 * 60, ResolutionMinutes = 24 * 60 },
        new() { OrganizationId = organizationId, Priority = TicketPriority.Medium, FirstResponseMinutes = 8 * 60, ResolutionMinutes = 72 * 60 },
        new() { OrganizationId = organizationId, Priority = TicketPriority.Low, FirstResponseMinutes = 24 * 60, ResolutionMinutes = 120 * 60 }
    ];

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}
