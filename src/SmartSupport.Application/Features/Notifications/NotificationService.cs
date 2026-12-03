using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Email;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Notifications;

public sealed record NotificationDto(
    Guid Id,
    NotificationType Type,
    string Title,
    string Message,
    string? Link,
    bool IsRead,
    DateTime CreatedAt);

public sealed class NotificationListQuery : PageQuery
{
    public bool UnreadOnly { get; set; }
}

/// <summary>A notification to deliver to one or more users of the current organization.</summary>
public sealed record NotificationRequest(
    IReadOnlyCollection<Guid> RecipientIds,
    NotificationType Type,
    string Title,
    string Message,
    string? Link,
    bool SendEmail = true);

public interface INotificationService
{
    /// <summary>Adds in-app notifications (saved with the caller's unit of work) and sends emails.</summary>
    Task NotifyAsync(NotificationRequest request, CancellationToken ct = default);

    Task<PagedResult<NotificationDto>> ListAsync(NotificationListQuery query, CancellationToken ct = default);
    Task<int> UnreadCountAsync(CancellationToken ct = default);
    Task MarkReadAsync(Guid id, CancellationToken ct = default);
    Task MarkAllReadAsync(CancellationToken ct = default);
}

internal sealed class NotificationService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IEmailSender emailSender,
    IRealtimeNotifier realtime,
    IOptions<AppOptions> appOptions,
    TimeProvider clock,
    ILogger<NotificationService> logger) : INotificationService
{
    public async Task NotifyAsync(NotificationRequest request, CancellationToken ct = default)
    {
        // Never notify people about their own actions.
        var recipients = request.RecipientIds.Where(id => id != currentUser.UserId).Distinct().ToList();
        if (recipients.Count == 0) return;

        // Only active members of the current tenant (the query filter scopes users to the tenant).
        var users = await db.Users.AsNoTracking()
            .Where(u => recipients.Contains(u.Id) && u.IsActive)
            .Select(u => new { u.Id, u.Email })
            .ToListAsync(ct);

        var created = users.Select(user => new Notification
        {
            UserId = user.Id,
            Type = request.Type,
            Title = Truncate(request.Title, 200),
            Message = Truncate(request.Message, 1000),
            Link = request.Link
        }).ToList();
        db.Notifications.AddRange(created);
        await db.SaveChangesAsync(ct);

        foreach (var n in created)
        {
            try
            {
                await realtime.NotificationAsync(n.UserId,
                    new NotificationDto(n.Id, n.Type, n.Title, n.Message, n.Link, n.IsRead, n.CreatedAt), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Real-time push failed for notification {NotificationId}", n.Id);
            }
        }

        if (!request.SendEmail) return;

        var baseUrl = appOptions.Value.FrontendBaseUrl.TrimEnd('/');
        foreach (var user in users.Where(u => !string.IsNullOrEmpty(u.Email)))
        {
            try
            {
                await emailSender.SendAsync(EmailTemplates.Notification(user.Email!, request.Title, request.Message,
                    $"{baseUrl}{request.Link}", appOptions.Value.Name), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Email is best-effort; the in-app notification is already stored.
                logger.LogError(ex, "Failed to email notification {Type} to user {UserId}", request.Type, user.Id);
            }
        }
    }

    public async Task<PagedResult<NotificationDto>> ListAsync(NotificationListQuery query, CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var q = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        if (query.UnreadOnly) q = q.Where(n => !n.IsRead);

        return await q.OrderByDescending(n => n.CreatedAt)
            .Select(n => new NotificationDto(n.Id, n.Type, n.Title, n.Message, n.Link, n.IsRead, n.CreatedAt))
            .ToPagedResultAsync(query, ct);
    }

    public Task<int> UnreadCountAsync(CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        return db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);
    }

    public async Task MarkReadAsync(Guid id, CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var notification = await db.Notifications.FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId, ct)
                           ?? throw NotFoundException.For("Notification", id);
        if (notification.IsRead) return;
        notification.IsRead = true;
        notification.ReadAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkAllReadAsync(CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var now = clock.GetUtcNow().UtcDateTime;
        await db.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAt, now), ct);
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
}
