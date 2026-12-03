using FluentValidation;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Tickets;

/// <summary>Derived SLA state shown on lists and the ticket header.</summary>
public enum SlaState { None, OnTrack, AtRisk, Breached, Met }

public sealed record TagDto(Guid Id, string Name, string? Color);

public sealed record PersonDto(Guid Id, string Name, string? Email, string? AvatarUrl);

public sealed record TicketListItemDto(
    Guid Id,
    int Number,
    string Reference,
    string Subject,
    TicketStatus Status,
    TicketPriority Priority,
    TicketChannel Channel,
    Guid? CategoryId,
    string? CategoryName,
    string? CategoryColor,
    PersonDto Customer,
    PersonDto? AssignedAgent,
    IReadOnlyList<TagDto> Tags,
    int MessageCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    DateTime? FirstResponseDueAt,
    DateTime? ResolutionDueAt,
    SlaState Sla,
    /// <summary>The deadline that matters now: first response until answered, then resolution.</summary>
    DateTime? NextDueAt,
    bool IsArchived);

public sealed record TicketAttachmentDto(Guid Id, Guid? MessageId, string FileName, string ContentType, long SizeBytes, DateTime CreatedAt);

public sealed record TicketMessageDto(
    Guid Id,
    PersonDto? Author,
    MessageAuthorType AuthorType,
    string Body,
    bool IsInternalNote,
    DateTime CreatedAt,
    IReadOnlyList<TicketAttachmentDto> Attachments);

public sealed record TicketHistoryDto(Guid Id, string? ActorName, string Action, string? Field, string? OldValue, string? NewValue, DateTime CreatedAt);

public sealed record TicketFeedbackDto(int Rating, string? Comment, DateTime CreatedAt);

public sealed record TicketDetailDto(
    TicketListItemDto Ticket,
    string Description,
    DateTime? FirstRespondedAt,
    DateTime? ResolvedAt,
    DateTime? ClosedAt,
    IReadOnlyList<TicketAttachmentDto> Attachments,
    IReadOnlyList<TicketMessageDto> Messages,
    TicketFeedbackDto? Feedback);

public sealed class TicketListQuery : PageQuery
{
    public TicketStatus? Status { get; set; }

    /// <summary>"active" = Open + InProgress + Pending (default view for agents).</summary>
    public string? View { get; set; }

    public TicketPriority? Priority { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? AssignedAgentId { get; set; }
    public bool? Unassigned { get; set; }
    public bool? Mine { get; set; }
    public Guid? TagId { get; set; }
    public Guid? CustomerId { get; set; }
    public bool? SlaBreached { get; set; }
    public bool IncludeArchived { get; set; }
}

/// <summary>Create a ticket. Staff must name the customer; customers always create for themselves.</summary>
public sealed record CreateTicketRequest(
    string Subject,
    string Description,
    TicketPriority? Priority,
    Guid? CategoryId,
    Guid? CustomerId,
    IReadOnlyList<Guid>? TagIds);

public sealed record UpdateTicketRequest(string Subject, TicketPriority Priority, TicketStatus Status, Guid? CategoryId);

public sealed record AssignTicketRequest(Guid? AgentId);

public sealed record AddTicketMessageRequest(string Body, bool IsInternalNote);

public sealed record SetTicketTagsRequest(IReadOnlyList<Guid> TagIds);

public sealed record TicketFeedbackRequest(int Rating, string? Comment);

public sealed class CreateTicketRequestValidator : AbstractValidator<CreateTicketRequest>
{
    public CreateTicketRequestValidator()
    {
        RuleFor(x => x.Subject).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(20_000);
        RuleFor(x => x.Priority).IsInEnum();
        RuleFor(x => x.TagIds).Must(t => t is null || t.Count <= 10).WithMessage("Use at most 10 tags.");
    }
}

public sealed class UpdateTicketRequestValidator : AbstractValidator<UpdateTicketRequest>
{
    public UpdateTicketRequestValidator()
    {
        RuleFor(x => x.Subject).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Priority).IsInEnum();
        RuleFor(x => x.Status).IsInEnum();
    }
}

public sealed class AddTicketMessageRequestValidator : AbstractValidator<AddTicketMessageRequest>
{
    public AddTicketMessageRequestValidator() => RuleFor(x => x.Body).NotEmpty().MaximumLength(20_000);
}

public sealed class SetTicketTagsRequestValidator : AbstractValidator<SetTicketTagsRequest>
{
    public SetTicketTagsRequestValidator() =>
        RuleFor(x => x.TagIds).NotNull().Must(t => t.Count <= 10).WithMessage("Use at most 10 tags.");
}

public sealed class TicketFeedbackRequestValidator : AbstractValidator<TicketFeedbackRequest>
{
    public TicketFeedbackRequestValidator()
    {
        RuleFor(x => x.Rating).InclusiveBetween(1, 5);
        RuleFor(x => x.Comment).MaximumLength(2000);
    }
}
