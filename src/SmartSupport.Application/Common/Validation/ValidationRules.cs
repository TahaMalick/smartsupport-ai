using FluentValidation;

namespace SmartSupport.Application.Common.Validation;

public static class ValidationRules
{
    public static readonly IReadOnlySet<string> ReservedSlugs = new HashSet<string>(StringComparer.Ordinal)
    {
        "api", "admin", "app", "auth", "www", "platform", "static", "assets", "help", "support", "hubs", "swagger"
    };

    /// <summary>Must stay in sync with IdentityOptions.Password in Infrastructure and the frontend Zod schema.</summary>
    public static IRuleBuilderOptions<T, string> StrongPassword<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .MinimumLength(8).MaximumLength(128)
            .Matches("[A-Z]").WithMessage("Password must contain an uppercase letter.")
            .Matches("[a-z]").WithMessage("Password must contain a lowercase letter.")
            .Matches("[0-9]").WithMessage("Password must contain a digit.")
            .Matches("[^a-zA-Z0-9]").WithMessage("Password must contain a special character.");

    public static IRuleBuilderOptions<T, string> PersonName<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MaximumLength(64);

    public static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MaximumLength(256).EmailAddress();

    public static IRuleBuilderOptions<T, string> OrganizationSlug<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .Matches("^[a-z0-9](?:[a-z0-9-]{1,48}[a-z0-9])$")
            .WithMessage("Use 3-50 lowercase letters, digits or hyphens; must start and end with a letter or digit.")
            .Must(s => !ReservedSlugs.Contains(s)).WithMessage("This URL is reserved.");

    public static IRuleBuilderOptions<T, string?> OptionalUrl<T>(this IRuleBuilder<T, string?> rule) =>
        rule.MaximumLength(512)
            .Must(u => string.IsNullOrWhiteSpace(u) ||
                       (Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)))
            .WithMessage("Must be a valid http(s) URL.");

    public static IRuleBuilderOptions<T, string?> OptionalTimeZone<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(tz => string.IsNullOrWhiteSpace(tz) || TimeZoneInfo.TryFindSystemTimeZoneById(tz, out _))
            .WithMessage("Unknown time zone.");

    public static IRuleBuilderOptions<T, string?> HexColor<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Matches("^#[0-9a-fA-F]{6}$").WithMessage("Use a hex color like #4F46E5.");
}
