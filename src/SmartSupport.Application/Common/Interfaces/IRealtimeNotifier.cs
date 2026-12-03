namespace SmartSupport.Application.Common.Interfaces;

/// <summary>
/// Pushes events to connected clients (implemented with SignalR in the API layer).
/// Every method targets an explicit audience (a user, an organization's staff), never "everyone".
/// Payloads are the same DTOs the REST API returns, so clients can update their caches directly.
/// </summary>
public interface IRealtimeNotifier
{
    /// <summary>A chat message was added: delivered to the organization's staff and to the conversation's customer.</summary>
    Task ConversationMessageAsync(Guid organizationId, Guid? customerId, object message, CancellationToken ct = default);

    /// <summary>A conversation changed status / assignment: same audience as messages.</summary>
    Task ConversationUpdatedAsync(Guid organizationId, Guid? customerId, object conversation, CancellationToken ct = default);

    /// <summary>A new in-app notification for one user.</summary>
    Task NotificationAsync(Guid userId, object notification, CancellationToken ct = default);
}
