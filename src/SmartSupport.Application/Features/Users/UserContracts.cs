using FluentValidation;
using SmartSupport.Application.Common.Validation;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Users;

public sealed record TeamMemberDto(
    Guid Id,
    string Email,
    string FirstName,
    string LastName,
    string? AvatarUrl,
    string? JobTitle,
    IReadOnlyList<string> Roles,
    bool IsActive,
    bool EmailConfirmed,
    DateTime? LastLoginAt,
    DateTime CreatedAt);

public sealed class UserListQuery : PageQuery
{
    /// <summary>Filter by role name (BusinessAdmin, SupportAgent, Customer).</summary>
    public string? Role { get; set; }
    public bool? IsActive { get; set; }
}

public sealed record ChangeUserRoleRequest(string Role);

public sealed record UpdateProfileRequest(string FirstName, string LastName, string? JobTitle, string? TimeZone, string? AvatarUrl);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed class ChangeUserRoleRequestValidator : AbstractValidator<ChangeUserRoleRequest>
{
    public ChangeUserRoleRequestValidator() =>
        RuleFor(x => x.Role).NotEmpty()
            .Must(r => Roles.TenantAssignable.Contains(r))
            .WithMessage($"Role must be one of: {string.Join(", ", Roles.TenantAssignable)}.");
}

public sealed class UpdateProfileRequestValidator : AbstractValidator<UpdateProfileRequest>
{
    public UpdateProfileRequestValidator()
    {
        RuleFor(x => x.FirstName).PersonName();
        RuleFor(x => x.LastName).PersonName();
        RuleFor(x => x.JobTitle).MaximumLength(100);
        RuleFor(x => x.TimeZone).OptionalTimeZone();
        RuleFor(x => x.AvatarUrl).OptionalUrl();
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty();
        RuleFor(x => x.NewPassword).StrongPassword()
            .NotEqual(x => x.CurrentPassword).WithMessage("New password must differ from the current one.");
    }
}
