using FluentValidation;
using SmartSupport.Application.Common.Validation;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Invitations;

public sealed record InvitationDto(
    Guid Id,
    string Email,
    string Role,
    InvitationStatus Status,
    DateTime ExpiresAt,
    DateTime CreatedAt,
    DateTime? AcceptedAt);

public sealed record InvitationPreviewDto(string OrganizationName, string Email, string Role, DateTime ExpiresAt);

public sealed record CreateInvitationRequest(string Email, string Role);

public sealed record AcceptInvitationRequest(string Token, string FirstName, string LastName, string Password);

public sealed class InvitationListQuery : PageQuery
{
    public InvitationStatus? Status { get; set; }
}

public sealed class CreateInvitationRequestValidator : AbstractValidator<CreateInvitationRequest>
{
    public CreateInvitationRequestValidator()
    {
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Role).NotEmpty()
            .Must(r => Roles.Staff.Contains(r))
            .WithMessage("Invitations are for team members: BusinessAdmin or SupportAgent. Customers sign up via the portal.");
    }
}

public sealed class AcceptInvitationRequestValidator : AbstractValidator<AcceptInvitationRequest>
{
    public AcceptInvitationRequestValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(256);
        RuleFor(x => x.FirstName).PersonName();
        RuleFor(x => x.LastName).PersonName();
        RuleFor(x => x.Password).StrongPassword();
    }
}
