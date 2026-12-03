using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Email;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Identity;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Features.Auth;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Invitations;

public interface IInvitationService
{
    Task<InvitationDto> CreateAsync(CreateInvitationRequest request, CancellationToken ct = default);
    Task<PagedResult<InvitationDto>> ListAsync(InvitationListQuery query, CancellationToken ct = default);
    Task RevokeAsync(Guid invitationId, CancellationToken ct = default);
    Task<InvitationDto> ResendAsync(Guid invitationId, CancellationToken ct = default);

    /// <summary>Anonymous: shows who invited whom before the invitee sets a password.</summary>
    Task<InvitationPreviewDto> PreviewAsync(string token, CancellationToken ct = default);

    /// <summary>Anonymous: creates the account in the inviting organization and signs the user in.</summary>
    Task<AuthResult> AcceptAsync(AcceptInvitationRequest request, CancellationToken ct = default);
}

internal sealed class InvitationService(
    IApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    ICurrentUser currentUser,
    ITokenService tokens,
    IEmailSender emailSender,
    IAuthService authService,
    IPlanLimitService planLimits,
    IAuditService audit,
    IOptions<AppOptions> appOptions,
    TimeProvider clock) : IInvitationService
{
    private readonly AppOptions _app = appOptions.Value;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<InvitationDto> CreateAsync(CreateInvitationRequest request, CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        var email = request.Email.Trim();
        var normalized = userManager.NormalizeEmail(email);

        if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.NormalizedEmail == normalized, ct))
            throw new ConflictException("A user with this email already exists.");

        await ExpireStaleInvitationsAsync(ct);
        if (await db.Invitations.AnyAsync(i => i.Email == email && i.Status == InvitationStatus.Pending, ct))
            throw new ConflictException("This person already has a pending invitation. Resend it instead.");

        await planLimits.EnsureStaffSeatAvailableAsync(orgId, 1, ct);

        var raw = tokens.GenerateOpaqueToken();
        var invitation = new Invitation
        {
            OrganizationId = orgId,
            Email = email,
            Role = request.Role,
            TokenHash = tokens.HashToken(raw),
            ExpiresAt = Now.AddDays(_app.InvitationExpiryDays),
            InvitedByUserId = currentUser.RequireUserId()
        };
        db.Invitations.Add(invitation);
        audit.Record("invitation.created", nameof(Invitation), invitation.Id.ToString(), new { email, request.Role });
        await db.SaveChangesAsync(ct);

        await SendAsync(invitation, raw, ct);
        return ToDto(invitation);
    }

    public async Task<PagedResult<InvitationDto>> ListAsync(InvitationListQuery query, CancellationToken ct = default)
    {
        await ExpireStaleInvitationsAsync(ct);
        var q = db.Invitations.AsNoTracking();
        if (query.Status is { } status) q = q.Where(i => i.Status == status);
        if (!string.IsNullOrWhiteSpace(query.Search)) q = q.Where(i => i.Email.Contains(query.Search.Trim()));

        return await q.OrderByDescending(i => i.CreatedAt)
            .Select(i => new InvitationDto(i.Id, i.Email, i.Role, i.Status, i.ExpiresAt, i.CreatedAt, i.AcceptedAt))
            .ToPagedResultAsync(query, ct);
    }

    public async Task RevokeAsync(Guid invitationId, CancellationToken ct = default)
    {
        var invitation = await FindAsync(invitationId, ct);
        if (invitation.Status != InvitationStatus.Pending)
            throw new BadRequestException("Only pending invitations can be revoked.");

        invitation.Status = InvitationStatus.Revoked;
        audit.Record("invitation.revoked", nameof(Invitation), invitation.Id.ToString());
        await db.SaveChangesAsync(ct);
    }

    public async Task<InvitationDto> ResendAsync(Guid invitationId, CancellationToken ct = default)
    {
        var invitation = await FindAsync(invitationId, ct);
        if (invitation.Status is InvitationStatus.Accepted or InvitationStatus.Revoked)
            throw new BadRequestException("This invitation can no longer be resent.");

        if (invitation.Status == InvitationStatus.Expired)
            await planLimits.EnsureStaffSeatAvailableAsync(invitation.OrganizationId, 1, ct);

        // Rotating the token invalidates any previously sent link.
        var raw = tokens.GenerateOpaqueToken();
        invitation.TokenHash = tokens.HashToken(raw);
        invitation.Status = InvitationStatus.Pending;
        invitation.ExpiresAt = Now.AddDays(_app.InvitationExpiryDays);
        await db.SaveChangesAsync(ct);

        await SendAsync(invitation, raw, ct);
        return ToDto(invitation);
    }

    public async Task<InvitationPreviewDto> PreviewAsync(string token, CancellationToken ct = default)
    {
        var invitation = await FindUsableByTokenAsync(token, ct);
        var orgName = await db.Organizations.IgnoreQueryFilters()
            .Where(o => o.Id == invitation.OrganizationId).Select(o => o.Name).FirstAsync(ct);
        return new InvitationPreviewDto(orgName, invitation.Email, invitation.Role, invitation.ExpiresAt);
    }

    public async Task<AuthResult> AcceptAsync(AcceptInvitationRequest request, CancellationToken ct = default)
    {
        var invitation = await FindUsableByTokenAsync(request.Token, ct);

        var orgActive = await db.Organizations.IgnoreQueryFilters()
            .AnyAsync(o => o.Id == invitation.OrganizationId && o.Status == OrganizationStatus.Active && !o.IsDeleted, ct);
        if (!orgActive) throw new ForbiddenException("This organization is not active.");

        var user = new ApplicationUser
        {
            OrganizationId = invitation.OrganizationId,
            Email = invitation.Email,
            UserName = invitation.Email,
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            EmailConfirmed = true // the invite link was delivered to this mailbox
        };

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            (await userManager.CreateAsync(user, request.Password)).ThrowIfFailed();
            (await userManager.AddToRoleAsync(user, invitation.Role)).ThrowIfFailed();

            invitation.Status = InvitationStatus.Accepted;
            invitation.AcceptedAt = Now;
            invitation.AcceptedUserId = user.Id;
            audit.Record("invitation.accepted", nameof(Invitation), invitation.Id.ToString(), null,
                invitation.OrganizationId, user.Id);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });

        return await authService.SignInAsync(user, ct);
    }

    // ------------------------------------------------------------------

    private async Task<Invitation> FindAsync(Guid id, CancellationToken ct) =>
        await db.Invitations.FirstOrDefaultAsync(i => i.Id == id, ct)
        ?? throw NotFoundException.For("Invitation", id);

    /// <summary>
    /// The token itself is the credential, so the tenant filter is bypassed here (the caller is
    /// anonymous). The lookup is by SHA-256 hash; raw tokens are never stored.
    /// </summary>
    private async Task<Invitation> FindUsableByTokenAsync(string token, CancellationToken ct)
    {
        var hash = tokens.HashToken(token);
        var invitation = await db.Invitations.IgnoreQueryFilters([QueryFilters.Tenant])
            .FirstOrDefaultAsync(i => i.TokenHash == hash, ct);

        if (invitation is null || !invitation.IsUsable(Now))
            throw new BadRequestException("This invitation is invalid or has expired.");
        return invitation;
    }

    private async Task ExpireStaleInvitationsAsync(CancellationToken ct)
    {
        var now = Now;
        await db.Invitations
            .Where(i => i.Status == InvitationStatus.Pending && i.ExpiresAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvitationStatus.Expired), ct);
    }

    private async Task SendAsync(Invitation invitation, string rawToken, CancellationToken ct)
    {
        var orgName = await db.Organizations.Where(o => o.Id == invitation.OrganizationId).Select(o => o.Name).FirstAsync(ct);
        var inviter = await db.Users.Where(u => u.Id == invitation.InvitedByUserId)
            .Select(u => u.FirstName + " " + u.LastName).FirstOrDefaultAsync(ct) ?? "A teammate";
        var link = $"{_app.FrontendBaseUrl.TrimEnd('/')}/accept-invitation?token={Uri.EscapeDataString(rawToken)}";

        await emailSender.SendAsync(
            EmailTemplates.Invitation(invitation.Email, orgName, inviter, invitation.Role, link, _app.Name), ct);
    }

    private static InvitationDto ToDto(Invitation i) =>
        new(i.Id, i.Email, i.Role, i.Status, i.ExpiresAt, i.CreatedAt, i.AcceptedAt);
}
