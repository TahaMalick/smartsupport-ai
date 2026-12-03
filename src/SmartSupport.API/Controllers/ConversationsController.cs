using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartSupport.Application.Features.Conversations;
using SmartSupport.Application.Features.Tickets;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.API.Controllers;

/// <summary>
/// Live chat. Customers start conversations and see only their own; admins and agents see every
/// conversation of their organization. Changes are also pushed on /hubs/support.
/// </summary>
[Route("api/conversations")]
[Authorize(Policy = Policies.TenantMember)]
public sealed class ConversationsController(IConversationService conversations) : ApiControllerBase
{
    /// <summary>Staff views: open (default), waiting, mine, closed, all. Customers always get their own.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<ConversationSummaryDto>>>> List([FromQuery] ConversationListQuery query, CancellationToken ct) =>
        Success(await conversations.ListAsync(query, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<ConversationDetailDto>>> Get(Guid id, CancellationToken ct) =>
        Success(await conversations.GetAsync(id, ct));

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.Ai)]
    public async Task<ActionResult<ApiResponse<ConversationDetailDto>>> Start(StartConversationRequest request, CancellationToken ct) =>
        Success(await conversations.StartAsync(request, ct), "Chat started.");

    [HttpPost("{id:guid}/messages")]
    [EnableRateLimiting(RateLimitPolicies.Ai)] // customer messages in assistant chats trigger an AI answer
    public async Task<ActionResult<ApiResponse<ChatMessageDto>>> Send(Guid id, SendChatMessageRequest request, CancellationToken ct) =>
        Success(await conversations.SendMessageAsync(id, request, ct));

    [HttpPost("{id:guid}/claim")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<ConversationDetailDto>>> Claim(Guid id, CancellationToken ct) =>
        Success(await conversations.ClaimAsync(id, ct), "You're now handling this chat.");

    [HttpPost("{id:guid}/assign")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<ConversationDetailDto>>> Assign(Guid id, AssignConversationRequest request, CancellationToken ct) =>
        Success(await conversations.AssignAsync(id, request, ct), "Chat reassigned.");

    [HttpPost("{id:guid}/close")]
    public async Task<ActionResult<ApiResponse<ConversationDetailDto>>> Close(Guid id, CancellationToken ct) =>
        Success(await conversations.CloseAsync(id, ct), "Chat closed.");

    /// <summary>Creates a ticket for the conversation's customer with the chat transcript.</summary>
    [HttpPost("{id:guid}/convert-to-ticket")]
    [Authorize(Policy = Policies.Staff)]
    public async Task<ActionResult<ApiResponse<TicketDetailDto>>> ConvertToTicket(Guid id, ConvertToTicketRequest request, CancellationToken ct) =>
        Success(await conversations.ConvertToTicketAsync(id, request, ct), "Ticket created from chat.");

    /// <summary>Moves a conversation from the AI assistant to the human queue (customer or staff).</summary>
    [HttpPost("{id:guid}/handoff")]
    public async Task<ActionResult<ApiResponse<ConversationDetailDto>>> Handoff(Guid id, HandoffRequest request, CancellationToken ct) =>
        Success(await conversations.HandoffAsync(id, request, ct), "A member of the team will join shortly.");

    /// <summary>Customer feedback on an assistant answer.</summary>
    [HttpPost("{id:guid}/messages/{messageId:guid}/feedback")]
    public async Task<ActionResult<ApiResponse<ChatMessageDto>>> Feedback(Guid id, Guid messageId, MessageFeedbackRequest request, CancellationToken ct) =>
        Success(await conversations.SetFeedbackAsync(id, messageId, request, ct), "Thanks for the feedback.");

    /// <summary>AI-drafted reply for the agent, grounded on public and internal knowledge documents.</summary>
    [HttpPost("{id:guid}/suggest-reply")]
    [Authorize(Policy = Policies.Staff)]
    [EnableRateLimiting(RateLimitPolicies.Ai)]
    public async Task<ActionResult<ApiResponse<SuggestedReplyDto>>> SuggestReply(Guid id, CancellationToken ct) =>
        Success(await conversations.SuggestReplyAsync(id, ct));
}
