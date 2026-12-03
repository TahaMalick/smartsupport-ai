using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Shared.Constants;

namespace SmartSupport.API.Realtime;

/// <summary>
/// Real-time channel for live chat and notifications (/hubs/support).
/// Authentication: the same JWT as the REST API (sent as access_token for WebSockets).
/// Each connection joins only its own groups: its user, and its organization's staff group if staff.
/// Joining a conversation (for typing indicators) re-checks access against the database.
/// </summary>
[Authorize(Policy = Policies.TenantMember)]
public sealed class SupportHub(IApplicationDbContext db, ITenantProvider tenant) : Hub
{
    public static string UserGroup(Guid userId) => $"user:{userId:N}";
    public static string StaffGroup(Guid organizationId) => $"org:{organizationId:N}:staff";
    public static string ConversationGroup(Guid conversationId) => $"conversation:{conversationId:N}";

    public override async Task OnConnectedAsync()
    {
        var (userId, orgId) = Identity();
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        if (IsStaff) await Groups.AddToGroupAsync(Context.ConnectionId, StaffGroup(orgId));
        await base.OnConnectedAsync();
    }

    /// <summary>Subscribe to typing indicators of a conversation the caller can access.</summary>
    public async Task JoinConversation(Guid conversationId)
    {
        if (!await CanAccessAsync(conversationId)) throw new HubException("Conversation not found.");
        await Groups.AddToGroupAsync(Context.ConnectionId, ConversationGroup(conversationId));
    }

    public Task LeaveConversation(Guid conversationId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, ConversationGroup(conversationId));

    /// <summary>Broadcasts "is typing" to the other participants of the conversation.</summary>
    public async Task Typing(Guid conversationId, bool isTyping)
    {
        if (!await CanAccessAsync(conversationId)) return;
        var (userId, _) = Identity();
        await Clients.OthersInGroup(ConversationGroup(conversationId)).SendAsync("Typing", new
        {
            conversationId,
            userId,
            name = Context.User?.FindFirst(CustomClaims.Name)?.Value ?? "Someone",
            isStaff = IsStaff,
            isTyping
        });
    }

    private bool IsStaff => Context.User?.IsInRole(Roles.BusinessAdmin) == true || Context.User?.IsInRole(Roles.SupportAgent) == true;

    private (Guid UserId, Guid OrganizationId) Identity()
    {
        var userId = Guid.Parse(Context.User!.FindFirst(CustomClaims.Subject)!.Value);
        var orgId = Guid.Parse(Context.User!.FindFirst(CustomClaims.OrganizationId)!.Value);
        return (userId, orgId);
    }

    private async Task<bool> CanAccessAsync(Guid conversationId)
    {
        var (userId, orgId) = Identity();
        tenant.UseTenant(orgId); // hub invocations don't flow the HTTP request; set the tenant explicitly
        var conversation = await db.Conversations.AsNoTracking()
            .Where(c => c.Id == conversationId)
            .Select(c => new { c.CustomerId })
            .FirstOrDefaultAsync(Context.ConnectionAborted);
        return conversation is not null && (IsStaff || conversation.CustomerId == userId);
    }
}

/// <summary>SignalR implementation of <see cref="IRealtimeNotifier"/>.</summary>
public sealed class SignalRRealtimeNotifier(IHubContext<SupportHub> hub) : IRealtimeNotifier
{
    public Task ConversationMessageAsync(Guid organizationId, Guid? customerId, object message, CancellationToken ct = default) =>
        hub.Clients.Groups(Audience(organizationId, customerId)).SendAsync("ConversationMessage", message, ct);

    public Task ConversationUpdatedAsync(Guid organizationId, Guid? customerId, object conversation, CancellationToken ct = default) =>
        hub.Clients.Groups(Audience(organizationId, customerId)).SendAsync("ConversationUpdated", conversation, ct);

    public Task NotificationAsync(Guid userId, object notification, CancellationToken ct = default) =>
        hub.Clients.Group(SupportHub.UserGroup(userId)).SendAsync("NotificationReceived", notification, ct);

    private static IReadOnlyList<string> Audience(Guid organizationId, Guid? customerId) =>
        customerId is { } c
            ? [SupportHub.StaffGroup(organizationId), SupportHub.UserGroup(c)]
            : [SupportHub.StaffGroup(organizationId)];
}
