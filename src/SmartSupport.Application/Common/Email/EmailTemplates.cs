using System.Net;
using SmartSupport.Application.Common.Interfaces;

namespace SmartSupport.Application.Common.Email;

/// <summary>Minimal transactional email templates. All user-supplied values are HTML-encoded.</summary>
internal static class EmailTemplates
{
    public static EmailMessage VerifyEmail(string to, string firstName, string link, string appName) =>
        Build(to, $"Verify your email for {appName}",
            $"Hi {firstName},",
            "Please confirm your email address to finish setting up your account.",
            "Verify email", link);

    public static EmailMessage PasswordReset(string to, string firstName, string link, string appName) =>
        Build(to, $"Reset your {appName} password",
            $"Hi {firstName},",
            "We received a request to reset your password. This link expires in 2 hours. If you did not request it, you can ignore this email.",
            "Reset password", link);

    public static EmailMessage Invitation(string to, string organizationName, string inviterName, string role,
        string link, string appName) =>
        Build(to, $"You've been invited to join {organizationName} on {appName}",
            "Hello,",
            $"{inviterName} invited you to join {organizationName} as {role}.",
            "Accept invitation", link);

    public static EmailMessage Notification(string to, string title, string message, string link, string appName) =>
        Build(to, $"{title} | {appName}", "Hello,", message, "View in SmartSupport", link);

    private static EmailMessage Build(string to, string subject, string greeting, string body, string cta, string link)
    {
        static string e(string value) => WebUtility.HtmlEncode(value);
        var html = $"""
            <div style="font-family:Inter,Segoe UI,Arial,sans-serif;max-width:560px;margin:auto;color:#111827">
              <h2 style="color:#4F46E5">SmartSupport AI</h2>
              <p>{e(greeting)}</p>
              <p>{e(body)}</p>
              <p><a href="{e(link)}" style="display:inline-block;background:#4F46E5;color:#fff;padding:10px 18px;border-radius:8px;text-decoration:none">{e(cta)}</a></p>
              <p style="color:#6B7280;font-size:12px">If the button does not work, paste this link into your browser:<br>{e(link)}</p>
            </div>
            """;
        var text = $"{greeting}\n\n{body}\n\n{cta}: {link}";
        return new EmailMessage(to, subject, html, text);
    }
}
