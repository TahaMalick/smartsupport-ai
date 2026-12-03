using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Features.Notifications;
using SmartSupport.Application.Features.Tickets;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Conversations;

public sealed record ChatMessageDto(
    Guid Id,
    Guid ConversationId,
    PersonDto? Sender,
    ChatMessageRole Role,
    string Content,
    DateTime CreatedAt);

public sealed record ConversationSummaryDto(
    Guid Id,
    string? Title,
    ConversationStatus Status,
    TicketChannel Channel,
    PersonDto? Customer,
    PersonDto? AssignedAgent,
    string? LastMessagePreview,
    DateTime? LastMessageAt,
    DateTime CreatedAt,
    DateTime? ClosedAt,
    Guid? TicketId,
    int MessageCount);

public sealed record ConversationDetailDto(ConversationSummaryDto Conversation, IReadOnlyList<ChatMessageDto> Messages);

public sealed class ConversationListQuery : PageQuery
{
    /// <summary>Staff views: waiting (needs an agent), mine, open (waiting + with agent), closed, all.</summary>
    public string? View { get; set; }
}

public sealed record StartConversationRequest(string Message, string? Title);
public sealed record SendChatMessageRequest(string Content);
public sealed record AssignConversationRequest(Guid? AgentId);
public sealed record ConvertToTicketRequest(string? Subject, TicketPriority? Priority, Guid? CategoryId);

public sealed class StartConversationRequestValidator : AbstractValidator<StartConversationRequest>
{
    public StartConversationRequestValidator()
    {
        RuleFor(x => x.Message).NotEmpty().MaximumLength(4000);
        RuleFor(x => x.Title).MaximumLength(200);
    }
}

public sealed class SendChatMessageRequestValidator : AbstractValidator<SendChatMessageRequest>
{
    public SendChatMessageRequestValidator() => RuleFor(x => x.Content).NotEmpty().MaximumLength(4000);
}

public sealed class ConvertToTicketRequestValidator : AbstractValidator<ConvertToTicketRequest>
{
    public ConvertToTicketRequestValidator()
    {
        RuleFor(x => x.Subject).MaximumLength(200);
        RuleFor(x => x.Priority).IsInEnum();
    }
}

public interface IConversationService
{
    Task<PagedResult<ConversationSummaryDto>> ListAsync(ConversationListQuery query, CancellationToken ct = default);
    Task<ConversationDetailDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<ConversationDetailDto> StartAsync(StartConversationRequest request, CancellationToken ct = default);
    Task<ChatMessageDto> SendMessageAsync(Guid id, SendChatMessageRequest request, CancellationToken ct = default);
    Task<ConversationDetailDto> ClaimAsync(Guid id, CancellationToken ct = default);
    Task<ConversationDetailDto> AssignAsync(Guid id, AssignConversationRequest request, CancellationToken ct = default);
    Task<ConversationDetailDto> CloseAsync(Guid id, CancellationToken ct = default);
    Task<TicketDetailDto> ConvertToTicketAsync(Guid id, ConvertToTicketRequest request, CancellationToken ct = default);
}

/// <summary>
/// Live chat between customers and agents. Customers see only their own conversations;
/// staff see every conversation of their organization. Every change is pushed in real time.
/// In Phase 4 new conversations start with the AI assistant (status Bot) and hand off to agents.
/// </summary>
internal sealed class ConversationService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IRealtimeNotifier realtime,
    INotificationService notifications,
    ITicketService tickets,
    TimeProvider clock,
    ILogger<ConversationService> logger) : IConversationService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private bool IsStaff => currentUser.IsInRole(Roles.BusinessAdmin) || currentUser.IsInRole(Roles.SupportAgent);

    // ================================================================ queries

    public async Task<PagedResult<ConversationSummaryDto>> ListAsync(ConversationListQuery query, CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var conversations = Visible().AsNoTracking();

        if (IsStaff)
        {
            conversations = query.View?.ToLowerInvariant() switch
            {
                "waiting" => conversations.Where(c => c.Status == ConversationStatus.WaitingForAgent),
                "mine" => conversations.Where(c => c.AssignedAgentId == userId && c.Status != ConversationStatus.Closed),
                "closed" => conversations.Where(c => c.Status == ConversationStatus.Closed),
                "all" => conversations,
                _ => conversations.Where(c => c.Status != ConversationStatus.Closed)
            };
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            conversations = conversations.Where(c =>
                (c.Title != null && c.Title.Contains(term)) ||
                (c.Customer != null && (c.Customer.Email!.Contains(term) || (c.Customer.FirstName + " " + c.Customer.LastName).Contains(term))));
        }

        var page = await Project(conversations.OrderByDescending(c => c.LastMessageAt ?? c.CreatedAt)).ToPagedResultAsync(query, ct);
        return page;
    }

    public async Task<ConversationDetailDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var summary = await Project(Visible().AsNoTracking().Where(c => c.Id == id)).FirstOrDefaultAsync(ct)
                      ?? throw NotFoundException.For("Conversation", id);

        var messages = await db.ChatMessages.AsNoTracking()
            .Where(m => m.ConversationId == id) // system lines ("X joined") are neutral and shown to everyone
            .OrderBy(m => m.CreatedAt)
            .Select(m => new ChatMessageDto(
                m.Id, m.ConversationId,
                m.SenderId == null ? null : db.Users.Where(u => u.Id == m.SenderId)
                    .Select(u => new PersonDto(u.Id, u.FirstName + " " + u.LastName, u.Email, u.AvatarUrl)).FirstOrDefault(),
                m.Role, m.Content, m.CreatedAt))
            .ToListAsync(ct);

        return new ConversationDetailDto(summary, messages);
    }

    // ================================================================ commands

    public async Task<ConversationDetailDto> StartAsync(StartConversationRequest request, CancellationToken ct = default)
    {
        if (IsStaff) throw new ForbiddenException("Conversations are started by customers.");
        var userId = currentUser.RequireUserId();
        var orgId = currentUser.RequireOrganizationId();
        var now = Now;

        var conversation = new Conversation
        {
            OrganizationId = orgId,
            CustomerId = userId,
            Title = string.IsNullOrWhiteSpace(request.Title) ? Preview(request.Message, 80) : request.Title.Trim(),
            Status = ConversationStatus.WaitingForAgent,
            Channel = TicketChannel.Chat,
            LastMessageAt = now
        };
        db.Conversations.Add(conversation);
        var message = new ChatMessage
        {
            ConversationId = conversation.Id,
            SenderId = userId,
            Role = ChatMessageRole.User,
            Content = request.Message.Trim()
        };
        db.ChatMessages.Add(message);
        await db.SaveChangesAsync(ct);

        var detail = await GetAsync(conversation.Id, ct);
        await PublishAsync(detail.Conversation, detail.Messages[^1], ct);

        // Let available agents know someone is waiting.
        var onlineAgents = await db.AgentAvailability.AsNoTracking()
            .Where(a => a.Status == AgentStatus.Online)
            .Select(a => a.UserId)
            .ToListAsync(ct);
        await notifications.NotifyAsync(new NotificationRequest(onlineAgents, NotificationType.ChatWaiting,
            "A customer is waiting in chat", Preview(message.Content, 160), $"/conversations?id={conversation.Id}", SendEmail: false), ct);

        return detail;
    }

    public async Task<ChatMessageDto> SendMessageAsync(Guid id, SendChatMessageRequest request, CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var isStaff = IsStaff;
        var conversation = await LoadAsync(id, ct);

        if (conversation.Status == ConversationStatus.Closed)
            throw new BadRequestException("This conversation has ended. Start a new chat if you need more help.");

        if (isStaff && conversation.AssignedAgentId is null)
        {
            // An agent answering a waiting customer takes the conversation.
            conversation.AssignedAgentId = userId;
            conversation.Status = ConversationStatus.WithAgent;
        }
        else if (isStaff && conversation.AssignedAgentId != userId && !currentUser.IsInRole(Roles.BusinessAdmin))
        {
            throw new ForbiddenException("This conversation is assigned to another agent.");
        }

        var now = Now;
        var message = new ChatMessage
        {
            ConversationId = id,
            SenderId = userId,
            Role = isStaff ? ChatMessageRole.Agent : ChatMessageRole.User,
            Content = request.Content.Trim()
        };
        db.ChatMessages.Add(message);
        conversation.LastMessageAt = now;
        await db.SaveChangesAsync(ct);

        var detail = await GetAsync(id, ct);
        var dto = detail.Messages.First(m => m.Id == message.Id);
        await PublishAsync(detail.Conversation, dto, ct);
        return dto;
    }

    public async Task<ConversationDetailDto> ClaimAsync(Guid id, CancellationToken ct = default) =>
        await AssignInternalAsync(id, currentUser.RequireUserId(), ct);

    public async Task<ConversationDetailDto> AssignAsync(Guid id, AssignConversationRequest request, CancellationToken ct = default)
    {
        if (request.AgentId is { } agentId && !await IsActiveStaffAsync(agentId, ct))
            throw ValidationException.For("agentId", "Conversations can only be assigned to active admins or agents of your organization.");
        return await AssignInternalAsync(id, request.AgentId, ct);
    }

    public async Task<ConversationDetailDto> CloseAsync(Guid id, CancellationToken ct = default)
    {
        var conversation = await LoadAsync(id, ct);
        if (conversation.Status != ConversationStatus.Closed)
        {
            var closedBy = IsStaff ? "the support team" : "the customer";
            conversation.Status = ConversationStatus.Closed;
            conversation.ClosedAt = Now;
            db.ChatMessages.Add(new ChatMessage
            {
                ConversationId = id,
                Role = ChatMessageRole.System,
                Content = $"Conversation closed by {closedBy}."
            });
            await db.SaveChangesAsync(ct);
        }

        var detail = await GetAsync(id, ct);
        await PublishAsync(detail.Conversation, detail.Messages.LastOrDefault(), ct);
        return detail;
    }

    public async Task<TicketDetailDto> ConvertToTicketAsync(Guid id, ConvertToTicketRequest request, CancellationToken ct = default)
    {
        EnsureStaff();
        var conversation = await LoadAsync(id, ct);
        if (conversation.CustomerId is not { } customerId)
            throw new BadRequestException("Anonymous chats can't be converted until the visitor shares an email address.");
        if (await db.Tickets.AnyAsync(t => t.SourceConversationId == id, ct))
            throw new ConflictException("A ticket was already created from this conversation.");

        var detail = await GetAsync(id, ct);
        var transcript = string.Join("\n\n", detail.Messages
            .Where(m => m.Role != ChatMessageRole.System)
            .Select(m => $"[{m.CreatedAt:yyyy-MM-dd HH:mm} UTC] {m.Sender?.Name ?? m.Role.ToString()}: {m.Content}"));
        var description = $"Created from a live chat conversation.\n\n{transcript}";
        if (description.Length > 20_000) description = description[..19_990] + "\n[...]";

        var subject = string.IsNullOrWhiteSpace(request.Subject)
            ? detail.Conversation.Title ?? "Chat follow-up"
            : request.Subject.Trim();

        var ticket = await tickets.CreateAsync(
            new CreateTicketRequest(Preview(subject, 200), description, request.Priority ?? TicketPriority.Medium,
                request.CategoryId, customerId, null),
            [], ct);

        var entity = await db.Tickets.FirstAsync(t => t.Id == ticket.Ticket.Id, ct);
        entity.SourceConversationId = id;
        entity.Channel = TicketChannel.Chat;
        if (conversation.AssignedAgentId is { } agent && entity.AssignedAgentId is null) entity.AssignedAgentId = agent;
        db.ChatMessages.Add(new ChatMessage
        {
            ConversationId = id,
            Role = ChatMessageRole.System,
            Content = $"Ticket {ticket.Ticket.Reference} was created to follow up on this conversation."
        });
        conversation.LastMessageAt = Now;
        await db.SaveChangesAsync(ct);

        var updated = await GetAsync(id, ct);
        await PublishAsync(updated.Conversation, updated.Messages.LastOrDefault(), ct);
        return await tickets.GetAsync(ticket.Ticket.Id, ct);
    }

    // ================================================================ helpers

    private IQueryable<Conversation> Visible()
    {
        if (IsStaff) return db.Conversations;
        var userId = currentUser.RequireUserId();
        return db.Conversations.Where(c => c.CustomerId == userId);
    }

    private async Task<Conversation> LoadAsync(Guid id, CancellationToken ct) =>
        await Visible().FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw NotFoundException.For("Conversation", id);

    private void EnsureStaff()
    {
        if (!IsStaff) throw new ForbiddenException("Only team members can do this.");
    }

    private async Task<ConversationDetailDto> AssignInternalAsync(Guid id, Guid? agentId, CancellationToken ct)
    {
        EnsureStaff();
        var conversation = await LoadAsync(id, ct);
        if (conversation.Status == ConversationStatus.Closed)
            throw new BadRequestException("This conversation has ended.");

        if (conversation.AssignedAgentId != agentId)
        {
            conversation.AssignedAgentId = agentId;
            conversation.Status = agentId is null ? ConversationStatus.WaitingForAgent : ConversationStatus.WithAgent;
            var agentName = agentId is { } a
                ? await db.Users.Where(u => u.Id == a).Select(u => u.FirstName).FirstOrDefaultAsync(ct)
                : null;
            db.ChatMessages.Add(new ChatMessage
            {
                ConversationId = id,
                Role = ChatMessageRole.System,
                Content = agentName is null ? "Waiting for the next available agent." : $"{agentName} joined the conversation."
            });
            await db.SaveChangesAsync(ct);

            if (agentId is { } assignee && assignee != currentUser.UserId)
                await notifications.NotifyAsync(new NotificationRequest([assignee], NotificationType.TicketAssigned,
                    "A chat was assigned to you", conversation.Title ?? "Live chat", $"/conversations?id={id}", SendEmail: false), ct);
        }

        var detail = await GetAsync(id, ct);
        await PublishAsync(detail.Conversation, detail.Messages.LastOrDefault(), ct);
        return detail;
    }

    private async Task<bool> IsActiveStaffAsync(Guid userId, CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        return await db.Users.AnyAsync(u => u.Id == userId && u.OrganizationId == orgId && u.IsActive &&
            db.UserRoles.Any(ur => ur.UserId == u.Id &&
                db.Roles.Any(r => r.Id == ur.RoleId && (r.Name == Roles.BusinessAdmin || r.Name == Roles.SupportAgent))), ct);
    }

    private IQueryable<ConversationSummaryDto> Project(IQueryable<Conversation> conversations) =>
        conversations.Select(c => new ConversationSummaryDto(
            c.Id,
            c.Title,
            c.Status,
            c.Channel,
            c.Customer == null ? null : new PersonDto(c.Customer.Id, c.Customer.FirstName + " " + c.Customer.LastName, c.Customer.Email, c.Customer.AvatarUrl),
            c.AssignedAgent == null ? null : new PersonDto(c.AssignedAgent.Id, c.AssignedAgent.FirstName + " " + c.AssignedAgent.LastName, c.AssignedAgent.Email, c.AssignedAgent.AvatarUrl),
            c.Messages.Where(m => m.Role != ChatMessageRole.System).OrderByDescending(m => m.CreatedAt).Select(m => m.Content).FirstOrDefault(),
            c.LastMessageAt,
            c.CreatedAt,
            c.ClosedAt,
            db.Tickets.Where(t => t.SourceConversationId == c.Id).Select(t => (Guid?)t.Id).FirstOrDefault(),
            c.Messages.Count(m => m.Role != ChatMessageRole.System)));

    private async Task PublishAsync(ConversationSummaryDto conversation, ChatMessageDto? message, CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        var customerId = conversation.Customer?.Id;
        try
        {
            if (message is not null) await realtime.ConversationMessageAsync(orgId, customerId, message, ct);
            await realtime.ConversationUpdatedAsync(orgId, customerId, conversation, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The data is saved; clients will catch up on their next refresh.
            logger.LogWarning(ex, "Real-time publish failed for conversation {ConversationId}", conversation.Id);
        }
    }

    private static string Preview(string text, int max)
    {
        var t = text.Trim().ReplaceLineEndings(" ");
        return t.Length <= max ? t : t[..(max - 1)] + "…";
    }
}
