using System.Buffers.Text;
using System.Text;
using Microsoft.AspNetCore.Identity;
using SmartSupport.Application.Common.Exceptions;

namespace SmartSupport.Application.Common.Identity;

internal static class IdentityResultExtensions
{
    /// <summary>Translates ASP.NET Identity errors into the application's exception types.</summary>
    public static void ThrowIfFailed(this IdentityResult result)
    {
        if (result.Succeeded) return;

        var errors = result.Errors.ToList();
        if (errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
            throw new ConflictException("An account with this email already exists.");

        if (errors.Any(e => e.Code == "InvalidToken"))
            throw new BadRequestException("The link is invalid or has expired.");

        if (errors.Any(e => e.Code == "PasswordMismatch"))
            throw ValidationException.For("currentPassword", "Current password is incorrect.");

        var passwordErrors = errors.Where(e => e.Code.StartsWith("Password", StringComparison.Ordinal)).ToList();
        if (passwordErrors.Count > 0)
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["password"] = passwordErrors.Select(e => e.Description).ToArray()
            });

        throw new BadRequestException(string.Join(" ", errors.Select(e => e.Description)));
    }
}

/// <summary>URL-safe encoding for Identity tokens placed in email links.</summary>
internal static class TokenEncoding
{
    public static string Encode(string token) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(token));

    public static string Decode(string encoded)
    {
        try
        {
            return Encoding.UTF8.GetString(Base64Url.DecodeFromChars(encoded));
        }
        catch (FormatException)
        {
            throw new BadRequestException("The link is invalid or has expired.");
        }
    }
}
