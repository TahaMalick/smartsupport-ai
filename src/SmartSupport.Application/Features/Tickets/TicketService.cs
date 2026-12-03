using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartSupport.Application.Common;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Files;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Features.Notifications;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;
using SmartSupport.Shared.Constants;
using SmartSupport.Shared.Results;

namespace SmartSupport.Application.Features.Tickets;

public interface ITicketService
{
    Task<PagedResult<TicketListItemDto>> ListAsync(TicketListQuery query, CancellationToken ct = default);
    Task<TicketDetailDto> GetAsync(Guid id, CancellationToken ct = default);
    Task<TicketDetailDto> CreateAsync(CreateTicketRequest request, IReadOnlyList<FileUpload> files, CancellationToken ct = default);
    Task<TicketDetailDto> UpdateAsync(Guid id, UpdateTicketRequest request, CancellationToken ct = default);
    Task<TicketDetailDto> AssignAsync(Guid id, AssignTicketRequest request, CancellationToken ct = default);
    Task<TicketDetailDto> AddMessageAsync(Guid id, AddTicketMessageRequest request, IReadOnlyList<FileUpload> files, CancellationToken ct = default);
    Task<TicketDetailDto> SetTagsAsync(Guid id, SetTicketTagsRequest request, CancellationToken ct = default);
    Task<TicketDetailDto> CloseAsync(Guid id, CancellationToken ct = default);
    Task<TicketDetailDto> SetArchivedAsync(Guid id, bool archived, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task<TicketDetailDto> SubmitFeedbackAsync(Guid id, TicketFeedbackRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<TicketHistoryDto>> GetHistoryAsync(Guid id, CancellationToken ct = default);
    Task<StoredFileStream> OpenAttachmentAsync(Guid ticketId, Guid attachmentId, CancellationToken ct = default);
}

/// <summary>
/// Ticket use cases. Visibility rules:
/// staff (Business Admin, Support Agent) see every ticket of their organization;
/// customers see only tickets they own and never see internal notes or their attachments.
/// The tenant itself is enforced by the global query filter and the save interceptor.
/// </summary>
internal sealed class TicketService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    INotificationService notifications,
    IFileStorage storage,
    IAuditService audit,
    TimeProvider clock,
    ILogger<TicketService> logger) : ITicketService
{
    // IReadOnlyList (not an array) so C# 14 does not bind .Contains to the span overload inside EF expression trees.
    private static readonly IReadOnlyList<TicketStatus> ActiveStatuses = [TicketStatus.Open, TicketStatus.InProgress, TicketStatus.Pending];

    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private bool IsStaff => currentUser.IsInRole(Roles.BusinessAdmin) || currentUser.IsInRole(Roles.SupportAgent);

    // ================================================================ queries

    public async Task<PagedResult<TicketListItemDto>> ListAsync(TicketListQuery query, CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var now = Now;
        var tickets = Visible().AsNoTracking();

        if (!query.IncludeArchived) tickets = tickets.Where(t => !t.IsArchived);
        if (query.Status is { } status) tickets = tickets.Where(t => t.Status == status);
        else if (string.Equals(query.View, "active", StringComparison.OrdinalIgnoreCase))
            tickets = tickets.Where(t => ActiveStatuses.Contains(t.Status));
        if (query.Priority is { } priority) tickets = tickets.Where(t => t.Priority == priority);
        if (query.CategoryId is { } categoryId) tickets = tickets.Where(t => t.CategoryId == categoryId);
        if (query.TagId is { } tagId) tickets = tickets.Where(t => t.Tags.Any(tt => tt.TagId == tagId));

        if (IsStaff)
        {
            if (query.Mine == true) tickets = tickets.Where(t => t.AssignedAgentId == userId);
            else if (query.Unassigned == true) tickets = tickets.Where(t => t.AssignedAgentId == null);
            else if (query.AssignedAgentId is { } agentId) tickets = tickets.Where(t => t.AssignedAgentId == agentId);
            if (query.CustomerId is { } customerId) tickets = tickets.Where(t => t.CustomerId == customerId);
        }

        if (query.SlaBreached == true) tickets = tickets.Where(IsBreached(now));

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            var digits = new string(term.Where(char.IsDigit).ToArray());
            var number = digits.Length is > 0 and <= 9 ? int.Parse(digits) : -1;
            tickets = tickets.Where(t =>
                t.Subject.Contains(term) ||
                t.Number == number ||
                t.Customer!.Email!.Contains(term) ||
                (t.Customer.FirstName + " " + t.Customer.LastName).Contains(term));
        }

        tickets = query.SortBy?.ToLowerInvariant() switch
        {
            "priority" => query.IsDescending
                ? tickets.OrderByDescending(PriorityRank).ThenByDescending(t => t.CreatedAt)
                : tickets.OrderBy(PriorityRank).ThenByDescending(t => t.CreatedAt),
            "number" => query.IsDescending ? tickets.OrderByDescending(t => t.Number) : tickets.OrderBy(t => t.Number),
            "due" => query.IsDescending ? tickets.OrderByDescending(t => t.ResolutionDueAt) : tickets.OrderBy(t => t.ResolutionDueAt),
            "createdat" => query.IsDescending ? tickets.OrderByDescending(t => t.CreatedAt) : tickets.OrderBy(t => t.CreatedAt),
            _ => query.IsDescending
                ? tickets.OrderByDescending(t => t.UpdatedAt ?? t.CreatedAt)
                : tickets.OrderBy(t => t.UpdatedAt ?? t.CreatedAt)
        };

        var page = await Project(tickets).ToPagedResultAsync(query, ct);
        var prefix = await TicketPrefixAsync(ct);
        return new PagedResult<TicketListItemDto>
        {
            Items = page.Items.Select(r => ToListItem(r, prefix, now)).ToList(),
            Page = page.Page,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount
        };
    }

    public async Task<TicketDetailDto> GetAsync(Guid id, CancellationToken ct = default)
    {
        var row = await Project(Visible().AsNoTracking().Where(t => t.Id == id)).FirstOrDefaultAsync(ct)
                  ?? throw NotFoundException.For("Ticket", id);

        var isStaff = IsStaff;
        var messages = await db.TicketMessages.AsNoTracking()
            .Where(m => m.TicketId == id && (isStaff || !m.IsInternalNote))
            .OrderBy(m => m.CreatedAt)
            .Select(m => new
            {
                m.Id, m.AuthorId, m.AuthorType, m.Body, m.IsInternalNote, m.CreatedAt,
                AuthorName = m.Author == null ? null : m.Author.FirstName + " " + m.Author.LastName,
                AuthorEmail = m.Author == null ? null : m.Author.Email,
                AuthorAvatar = m.Author == null ? null : m.Author.AvatarUrl
            })
            .ToListAsync(ct);

        var visibleMessageIds = messages.Select(m => m.Id).ToHashSet();
        var attachments = (await db.TicketAttachments.AsNoTracking()
                .Where(a => a.TicketId == id)
                .OrderBy(a => a.CreatedAt)
                .Select(a => new TicketAttachmentDto(a.Id, a.MessageId, a.FileName, a.ContentType, a.SizeBytes, a.CreatedAt))
                .ToListAsync(ct))
            .Where(a => a.MessageId is null || visibleMessageIds.Contains(a.MessageId.Value))
            .ToList();

        var feedback = await db.CustomerFeedback.AsNoTracking()
            .Where(f => f.TicketId == id)
            .OrderByDescending(f => f.CreatedAt)
            .Select(f => new TicketFeedbackDto(f.Rating, f.Comment, f.CreatedAt))
            .FirstOrDefaultAsync(ct);

        var description = await db.Tickets.AsNoTracking().Where(t => t.Id == id)
            .Select(t => new { t.Description, t.FirstRespondedAt, t.ResolvedAt, t.ClosedAt }).FirstAsync(ct);

        return new TicketDetailDto(
            ToListItem(row, await TicketPrefixAsync(ct), Now),
            description.Description,
            description.FirstRespondedAt,
            description.ResolvedAt,
            description.ClosedAt,
            attachments.Where(a => a.MessageId is null).ToList(),
            messages.Select(m => new TicketMessageDto(
                m.Id,
                m.AuthorId is { } authorId ? new PersonDto(authorId, m.AuthorName ?? "Unknown", m.AuthorEmail, m.AuthorAvatar) : null,
                m.AuthorType, m.Body, m.IsInternalNote, m.CreatedAt,
                attachments.Where(a => a.MessageId == m.Id).ToList())).ToList(),
            feedback);
    }

    public async Task<IReadOnlyList<TicketHistoryDto>> GetHistoryAsync(Guid id, CancellationToken ct = default)
    {
        EnsureStaff();
        if (!await db.Tickets.AnyAsync(t => t.Id == id, ct)) throw NotFoundException.For("Ticket", id);

        return await db.TicketHistory.AsNoTracking()
            .Where(h => h.TicketId == id)
            .OrderByDescending(h => h.CreatedAt)
            .Select(h => new TicketHistoryDto(
                h.Id,
                db.Users.Where(u => u.Id == h.ActorId).Select(u => u.FirstName + " " + u.LastName).FirstOrDefault(),
                h.Action, h.Field, h.OldValue, h.NewValue, h.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<StoredFileStream> OpenAttachmentAsync(Guid ticketId, Guid attachmentId, CancellationToken ct = default)
    {
        if (!await Visible().AnyAsync(t => t.Id == ticketId, ct)) throw NotFoundException.For("Ticket", ticketId);

        var isStaff = IsStaff;
        var attachment = await db.TicketAttachments.AsNoTracking()
                             .Where(a => a.Id == attachmentId && a.TicketId == ticketId)
                             .Where(a => isStaff || a.MessageId == null ||
                                         db.TicketMessages.Any(m => m.Id == a.MessageId && !m.IsInternalNote))
                             .FirstOrDefaultAsync(ct)
                         ?? throw NotFoundException.For("Attachment", attachmentId);

        var stream = await storage.OpenReadAsync(attachment.StorageKey, ct)
                     ?? throw new NotFoundException("The file is no longer available.");
        return new StoredFileStream(stream, attachment.FileName, attachment.ContentType);
    }

    // ================================================================ commands

    public async Task<TicketDetailDto> CreateAsync(CreateTicketRequest request, IReadOnlyList<FileUpload> files, CancellationToken ct = default)
    {
        var orgId = currentUser.RequireOrganizationId();
        var userId = currentUser.RequireUserId();
        var isStaff = IsStaff;

        Guid customerId;
        if (isStaff)
        {
            customerId = request.CustomerId
                         ?? throw ValidationException.For("customerId", "Choose the customer this ticket is for.");
            if (!await db.Users.AnyAsync(u => u.Id == customerId && u.OrganizationId == orgId && u.IsActive, ct))
                throw ValidationException.For("customerId", "That customer doesn't exist in your organization.");
        }
        else
        {
            customerId = userId; // customers can only open tickets for themselves
        }

        await EnsureCategoryAsync(request.CategoryId, ct);
        var tagIds = isStaff ? await ValidateTagsAsync(request.TagIds ?? [], ct) : [];
        await EnsureMonthlyTicketLimitAsync(orgId, ct);
        var validatedFiles = await ValidateFilesAsync(files, ct);

        var now = Now;
        var priority = request.Priority ?? TicketPriority.Medium;
        var sla = await db.SlaPolicies.AsNoTracking().FirstOrDefaultAsync(p => p.Priority == priority, ct);
        var settings = await db.OrganizationSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        var autoAssignee = settings?.AutoAssignTickets == true ? await PickAgentAsync(ct) : null;

        var ticket = new Ticket
        {
            OrganizationId = orgId,
            Subject = request.Subject.Trim(),
            Description = request.Description.Trim(),
            Priority = priority,
            CategoryId = request.CategoryId,
            CustomerId = customerId,
            AssignedAgentId = autoAssignee,
            Channel = TicketChannel.Web,
            FirstResponseDueAt = sla is null ? null : now.AddMinutes(sla.FirstResponseMinutes),
            ResolutionDueAt = sla is null ? null : now.AddMinutes(sla.ResolutionMinutes)
        };

        var savedKeys = new List<string>();
        try
        {
            var attachments = await StoreFilesAsync(orgId, ticket.Id, null, validatedFiles, savedKeys, ct);

            var strategy = db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                ticket.Number = await NextTicketNumberAsync(orgId, ct);
                db.Tickets.Add(ticket);
                db.TicketTags.AddRange(tagIds.Select(t => new TicketTag { TicketId = ticket.Id, TagId = t, OrganizationId = orgId }));
                db.TicketAttachments.AddRange(attachments);
                AddHistory(ticket.Id, "created", null, null, null);
                if (autoAssignee is not null) AddHistory(ticket.Id, "assigned", "assignee", null, await UserNameAsync(autoAssignee.Value, ct));
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            });
        }
        catch
        {
            await DeleteFilesAsync(savedKeys);
            throw;
        }

        var reference = $"{await TicketPrefixAsync(ct)}-{ticket.Number:D5}";
        var link = $"/tickets/{ticket.Id}";
        if (isStaff)
        {
            await notifications.NotifyAsync(new NotificationRequest([customerId], NotificationType.TicketCreated,
                $"Request {reference} opened for you", $"\"{ticket.Subject}\". We'll keep you posted here.", link), ct);
        }
        else
        {
            var recipients = autoAssignee is { } a ? [a] : await StaffIdsAsync(ct);
            await notifications.NotifyAsync(new NotificationRequest(recipients, NotificationType.TicketCreated,
                $"New ticket {reference}", ticket.Subject, link, SendEmail: autoAssignee is not null), ct);
        }
        if (autoAssignee is { } assignee && isStaff)
            await NotifyAssignedAsync(assignee, reference, ticket, ct);

        return await GetAsync(ticket.Id, ct);
    }

    public async Task<TicketDetailDto> UpdateAsync(Guid id, UpdateTicketRequest request, CancellationToken ct = default)
    {
        EnsureStaff();
        var ticket = await LoadAsync(id, ct);
        await EnsureCategoryAsync(request.CategoryId, ct);
        var oldStatus = ticket.Status;

        if (ticket.Subject != request.Subject.Trim())
        {
            AddHistory(id, "updated", "subject", ticket.Subject, request.Subject.Trim());
            ticket.Subject = request.Subject.Trim();
        }

        if (ticket.Priority != request.Priority)
        {
            AddHistory(id, "updated", "priority", ticket.Priority.ToString(), request.Priority.ToString());
            ticket.Priority = request.Priority;
            await ApplySlaAsync(ticket, ct);
        }

        if (ticket.CategoryId != request.CategoryId)
        {
            AddHistory(id, "updated", "category", await CategoryNameAsync(ticket.CategoryId, ct), await CategoryNameAsync(request.CategoryId, ct));
            ticket.CategoryId = request.CategoryId;
        }

        if (ticket.Status != request.Status) ChangeStatus(ticket, request.Status);

        await db.SaveChangesAsync(ct);
        if (oldStatus != ticket.Status) await NotifyStatusChangedAsync(ticket, ct);
        return await GetAsync(id, ct);
    }

    public async Task<TicketDetailDto> AssignAsync(Guid id, AssignTicketRequest request, CancellationToken ct = default)
    {
        EnsureStaff();
        var ticket = await LoadAsync(id, ct);
        if (ticket.AssignedAgentId == request.AgentId) return await GetAsync(id, ct);

        if (request.AgentId is { } agentId && !await IsActiveStaffAsync(agentId, ct))
            throw ValidationException.For("agentId", "Tickets can only be assigned to active admins or agents of your organization.");

        var before = ticket.AssignedAgentId is { } prev ? await UserNameAsync(prev, ct) : null;
        var after = request.AgentId is { } next ? await UserNameAsync(next, ct) : null;
        ticket.AssignedAgentId = request.AgentId;
        AddHistory(id, request.AgentId is null ? "unassigned" : "assigned", "assignee", before, after);
        await db.SaveChangesAsync(ct);

        if (request.AgentId is { } assignee)
            await NotifyAssignedAsync(assignee, await ReferenceAsync(ticket, ct), ticket, ct);
        return await GetAsync(id, ct);
    }

    public async Task<TicketDetailDto> AddMessageAsync(Guid id, AddTicketMessageRequest request, IReadOnlyList<FileUpload> files, CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var orgId = currentUser.RequireOrganizationId();
        var isStaff = IsStaff;
        var ticket = await LoadAsync(id, ct);

        if (request.IsInternalNote && !isStaff)
            throw new ForbiddenException("Only team members can add internal notes.");
        if (ticket.Status == TicketStatus.Closed && !isStaff)
            throw new BadRequestException("This request is closed. Please open a new one.");
        if (files.Count > FileUploadRules.MaxFilesPerMessage)
            throw ValidationException.For("files", $"Attach at most {FileUploadRules.MaxFilesPerMessage} files per message.");

        var validatedFiles = await ValidateFilesAsync(files, ct);
        var now = Now;
        var message = new TicketMessage
        {
            TicketId = id,
            AuthorId = userId,
            AuthorType = isStaff ? MessageAuthorType.Agent : MessageAuthorType.Customer,
            Body = request.Body.Trim(),
            IsInternalNote = request.IsInternalNote
        };

        var oldStatus = ticket.Status;
        if (!request.IsInternalNote)
        {
            if (isStaff)
            {
                if (ticket.FirstRespondedAt is null)
                {
                    ticket.FirstRespondedAt = now;
                    if (ticket.FirstResponseDueAt is { } due && now > due) ticket.SlaBreached = true;
                }
                if (ticket.AssignedAgentId is null)
                {
                    ticket.AssignedAgentId = userId;
                    AddHistory(id, "assigned", "assignee", null, await UserNameAsync(userId, ct));
                }
                if (ticket.Status == TicketStatus.Open) ChangeStatus(ticket, TicketStatus.InProgress);
            }
            else if (ticket.Status is TicketStatus.Pending or TicketStatus.Resolved)
            {
                ChangeStatus(ticket, TicketStatus.Open); // the customer replied: back in the queue
            }
        }
        ticket.UpdatedAt = now; // keeps "recently updated" sorting accurate even without field changes

        var savedKeys = new List<string>();
        try
        {
            var attachments = await StoreFilesAsync(orgId, id, message.Id, validatedFiles, savedKeys, ct);
            db.TicketMessages.Add(message);
            db.TicketAttachments.AddRange(attachments);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await DeleteFilesAsync(savedKeys);
            throw;
        }

        var reference = await ReferenceAsync(ticket, ct);
        var link = $"/tickets/{id}";
        if (!request.IsInternalNote)
        {
            if (isStaff)
            {
                await notifications.NotifyAsync(new NotificationRequest([ticket.CustomerId], NotificationType.TicketReplied,
                    $"New reply on {reference}", Preview(message.Body), link), ct);
            }
            else
            {
                var recipients = ticket.AssignedAgentId is { } agent ? [agent] : await StaffIdsAsync(ct);
                await notifications.NotifyAsync(new NotificationRequest(recipients, NotificationType.TicketReplied,
                    $"Customer replied on {reference}", Preview(message.Body), link), ct);
            }
        }
        else if (ticket.AssignedAgentId is { } assignee)
        {
            await notifications.NotifyAsync(new NotificationRequest([assignee], NotificationType.Mention,
                $"Internal note on {reference}", Preview(message.Body), link, SendEmail: false), ct);
        }

        if (oldStatus != ticket.Status && isStaff) await NotifyStatusChangedAsync(ticket, ct, sendToCustomer: false);
        return await GetAsync(id, ct);
    }

    public async Task<TicketDetailDto> SetTagsAsync(Guid id, SetTicketTagsRequest request, CancellationToken ct = default)
    {
        EnsureStaff();
        var ticket = await LoadAsync(id, ct);
        var wanted = await ValidateTagsAsync(request.TagIds, ct);

        var existing = await db.TicketTags.Where(t => t.TicketId == id).ToListAsync(ct);
        var existingIds = existing.Select(t => t.TagId).ToHashSet();
        if (existingIds.SetEquals(wanted)) return await GetAsync(id, ct);

        db.TicketTags.RemoveRange(existing.Where(t => !wanted.Contains(t.TagId)));
        db.TicketTags.AddRange(wanted.Where(t => !existingIds.Contains(t))
            .Select(t => new TicketTag { TicketId = id, TagId = t, OrganizationId = ticket.OrganizationId }));

        var names = await db.Tags.Where(t => wanted.Contains(t.Id)).OrderBy(t => t.Name).Select(t => t.Name).ToListAsync(ct);
        AddHistory(id, "updated", "tags", null, names.Count == 0 ? "(none)" : string.Join(", ", names));
        ticket.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<TicketDetailDto> CloseAsync(Guid id, CancellationToken ct = default)
    {
        var ticket = await LoadAsync(id, ct);
        if (ticket.Status == TicketStatus.Closed) return await GetAsync(id, ct);
        ChangeStatus(ticket, TicketStatus.Closed);
        await db.SaveChangesAsync(ct);
        await NotifyStatusChangedAsync(ticket, ct);
        return await GetAsync(id, ct);
    }

    public async Task<TicketDetailDto> SetArchivedAsync(Guid id, bool archived, CancellationToken ct = default)
    {
        EnsureStaff();
        var ticket = await LoadAsync(id, ct);
        if (ticket.IsArchived == archived) return await GetAsync(id, ct);
        ticket.IsArchived = archived;
        AddHistory(id, archived ? "archived" : "unarchived", null, null, null);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        if (!currentUser.IsInRole(Roles.BusinessAdmin))
            throw new ForbiddenException("Only admins can delete tickets.");
        var ticket = await LoadAsync(id, ct);
        db.Tickets.Remove(ticket); // converted to a soft delete by the persistence interceptor
        audit.Record("ticket.deleted", nameof(Ticket), id.ToString(), new { ticket.Number });
        await db.SaveChangesAsync(ct);
    }

    public async Task<TicketDetailDto> SubmitFeedbackAsync(Guid id, TicketFeedbackRequest request, CancellationToken ct = default)
    {
        var userId = currentUser.RequireUserId();
        var ticket = await LoadAsync(id, ct);
        if (ticket.CustomerId != userId)
            throw new ForbiddenException("Only the customer who opened this request can rate it.");
        if (ticket.Status is not (TicketStatus.Resolved or TicketStatus.Closed))
            throw new BadRequestException("You can rate a request once it's resolved.");

        var feedback = await db.CustomerFeedback.FirstOrDefaultAsync(f => f.TicketId == id && f.CustomerId == userId, ct);
        if (feedback is null)
        {
            feedback = new CustomerFeedback { TicketId = id, CustomerId = userId };
            db.CustomerFeedback.Add(feedback);
        }
        feedback.Rating = request.Rating;
        feedback.Comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
        AddHistory(id, "rated", "rating", null, request.Rating.ToString());
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    // ================================================================ helpers: visibility & projection

    private IQueryable<Ticket> Visible()
    {
        if (IsStaff) return db.Tickets;
        var userId = currentUser.RequireUserId();
        return db.Tickets.Where(t => t.CustomerId == userId);
    }

    private async Task<Ticket> LoadAsync(Guid id, CancellationToken ct) =>
        await Visible().FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw NotFoundException.For("Ticket", id);

    private sealed class TicketRow
    {
        public Guid Id { get; init; }
        public int Number { get; init; }
        public string Subject { get; init; } = "";
        public TicketStatus Status { get; init; }
        public TicketPriority Priority { get; init; }
        public TicketChannel Channel { get; init; }
        public Guid? CategoryId { get; init; }
        public string? CategoryName { get; init; }
        public string? CategoryColor { get; init; }
        public Guid CustomerId { get; init; }
        public string CustomerName { get; init; } = "";
        public string? CustomerEmail { get; init; }
        public string? CustomerAvatar { get; init; }
        public Guid? AgentId { get; init; }
        public string? AgentName { get; init; }
        public string? AgentEmail { get; init; }
        public string? AgentAvatar { get; init; }
        public List<TagDto> Tags { get; init; } = [];
        public int MessageCount { get; init; }
        public DateTime CreatedAt { get; init; }
        public DateTime? UpdatedAt { get; init; }
        public DateTime? FirstResponseDueAt { get; init; }
        public DateTime? ResolutionDueAt { get; init; }
        public DateTime? FirstRespondedAt { get; init; }
        public DateTime? ResolvedAt { get; init; }
        public DateTime? ClosedAt { get; init; }
        public bool SlaBreached { get; init; }
        public bool IsArchived { get; init; }
    }

    private IQueryable<TicketRow> Project(IQueryable<Ticket> tickets)
    {
        var isStaff = IsStaff;
        return tickets.Select(t => new TicketRow
        {
            Id = t.Id,
            Number = t.Number,
            Subject = t.Subject,
            Status = t.Status,
            Priority = t.Priority,
            Channel = t.Channel,
            CategoryId = t.CategoryId,
            CategoryName = t.Category == null ? null : t.Category.Name,
            CategoryColor = t.Category == null ? null : t.Category.Color,
            CustomerId = t.CustomerId,
            CustomerName = t.Customer!.FirstName + " " + t.Customer.LastName,
            CustomerEmail = t.Customer.Email,
            CustomerAvatar = t.Customer.AvatarUrl,
            AgentId = t.AssignedAgentId,
            AgentName = t.AssignedAgent == null ? null : t.AssignedAgent.FirstName + " " + t.AssignedAgent.LastName,
            AgentEmail = t.AssignedAgent == null ? null : t.AssignedAgent.Email,
            AgentAvatar = t.AssignedAgent == null ? null : t.AssignedAgent.AvatarUrl,
            Tags = t.Tags.OrderBy(tt => tt.Tag!.Name).Select(tt => new TagDto(tt.TagId, tt.Tag!.Name, tt.Tag.Color)).ToList(),
            MessageCount = t.Messages.Count(m => isStaff || !m.IsInternalNote),
            CreatedAt = t.CreatedAt,
            UpdatedAt = t.UpdatedAt,
            FirstResponseDueAt = t.FirstResponseDueAt,
            ResolutionDueAt = t.ResolutionDueAt,
            FirstRespondedAt = t.FirstRespondedAt,
            ResolvedAt = t.ResolvedAt,
            ClosedAt = t.ClosedAt,
            SlaBreached = t.SlaBreached,
            IsArchived = t.IsArchived
        });
    }

    private static TicketListItemDto ToListItem(TicketRow r, string prefix, DateTime now) => new(
        r.Id, r.Number, $"{prefix}-{r.Number:D5}", r.Subject, r.Status, r.Priority, r.Channel,
        r.CategoryId, r.CategoryName, r.CategoryColor,
        new PersonDto(r.CustomerId, r.CustomerName, r.CustomerEmail, r.CustomerAvatar),
        r.AgentId is { } agentId ? new PersonDto(agentId, r.AgentName ?? "", r.AgentEmail, r.AgentAvatar) : null,
        r.Tags, r.MessageCount, r.CreatedAt, r.UpdatedAt, r.FirstResponseDueAt, r.ResolutionDueAt,
        TicketSla.Compute(r.Status, r.FirstResponseDueAt, r.ResolutionDueAt, r.FirstRespondedAt, r.ResolvedAt ?? r.ClosedAt, r.SlaBreached, now),
        r.FirstRespondedAt is null ? r.FirstResponseDueAt ?? r.ResolutionDueAt : r.ResolutionDueAt,
        r.IsArchived);

    private static readonly Expression<Func<Ticket, int>> PriorityRank = t =>
        t.Priority == TicketPriority.Urgent ? 3 : t.Priority == TicketPriority.High ? 2 : t.Priority == TicketPriority.Medium ? 1 : 0;

    private static Expression<Func<Ticket, bool>> IsBreached(DateTime now) => t =>
        t.SlaBreached ||
        (t.ResolvedAt == null && t.ClosedAt == null &&
         ((t.ResolutionDueAt != null && t.ResolutionDueAt < now) ||
          (t.FirstRespondedAt == null && t.FirstResponseDueAt != null && t.FirstResponseDueAt < now)));

    // ================================================================ helpers: rules

    private void EnsureStaff()
    {
        if (!IsStaff) throw new ForbiddenException("Only team members can do this.");
    }

    private void ChangeStatus(Ticket ticket, TicketStatus status)
    {
        var now = Now;
        AddHistory(ticket.Id, "status_changed", "status", ticket.Status.ToString(), status.ToString());

        switch (status)
        {
            case TicketStatus.Resolved:
                ticket.ResolvedAt = now;
                ticket.ClosedAt = null;
                if (ticket.ResolutionDueAt is { } due && now > due) ticket.SlaBreached = true;
                break;
            case TicketStatus.Closed:
                ticket.ClosedAt = now;
                ticket.ResolvedAt ??= now;
                if (ticket.ResolutionDueAt is { } closeDue && ticket.ResolvedAt > closeDue) ticket.SlaBreached = true;
                break;
            default:
                // Re-opened: the resolution clock continues from the original due date.
                ticket.ResolvedAt = null;
                ticket.ClosedAt = null;
                break;
        }
        ticket.Status = status;
    }

    /// <summary>Recomputes due dates from creation time after a priority change (only for open clocks).</summary>
    private async Task ApplySlaAsync(Ticket ticket, CancellationToken ct)
    {
        var policy = await db.SlaPolicies.AsNoTracking().FirstOrDefaultAsync(p => p.Priority == ticket.Priority, ct);
        if (policy is null) return;
        if (ticket.FirstRespondedAt is null) ticket.FirstResponseDueAt = ticket.CreatedAt.AddMinutes(policy.FirstResponseMinutes);
        if (ticket.ResolvedAt is null) ticket.ResolutionDueAt = ticket.CreatedAt.AddMinutes(policy.ResolutionMinutes);
    }

    private void AddHistory(Guid ticketId, string action, string? field, string? oldValue, string? newValue) =>
        db.TicketHistory.Add(new TicketHistory
        {
            TicketId = ticketId,
            ActorId = currentUser.UserId,
            Action = action,
            Field = field,
            OldValue = Truncate(oldValue, 512),
            NewValue = Truncate(newValue, 512)
        });

    /// <summary>Atomic per-tenant counter: the UPDATE row lock serializes concurrent creators.</summary>
    private async Task<int> NextTicketNumberAsync(Guid orgId, CancellationToken ct)
    {
        var updated = await db.TicketCounters
            .Where(c => c.OrganizationId == orgId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.LastNumber, c => c.LastNumber + 1), ct);

        if (updated == 0)
        {
            var max = await db.Tickets.IgnoreQueryFilters().Where(t => t.OrganizationId == orgId).MaxAsync(t => (int?)t.Number, ct) ?? 0;
            db.TicketCounters.Add(new TicketCounter { OrganizationId = orgId, LastNumber = max + 1 });
            await db.SaveChangesAsync(ct);
            return max + 1;
        }

        return await db.TicketCounters.AsNoTracking()
            .Where(c => c.OrganizationId == orgId).Select(c => c.LastNumber).FirstAsync(ct);
    }

    private async Task EnsureMonthlyTicketLimitAsync(Guid orgId, CancellationToken ct)
    {
        var limit = await db.Subscriptions.Where(s => s.OrganizationId == orgId)
            .Select(s => s.Plan!.MaxTicketsPerMonth).FirstOrDefaultAsync(ct);
        if (limit is null) return;

        var now = Now;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var used = await db.Tickets.IgnoreQueryFilters([QueryFilters.SoftDelete]).CountAsync(t => t.CreatedAt >= monthStart, ct);
        if (used >= limit)
            throw new ForbiddenException(IsStaff
                ? $"Your plan's limit of {limit} tickets this month has been reached. Upgrade to create more."
                : "We can't accept new requests online right now. Please contact us by email.");
    }

    private async Task EnsureCategoryAsync(Guid? categoryId, CancellationToken ct)
    {
        if (categoryId is { } id && !await db.TicketCategories.AnyAsync(c => c.Id == id, ct))
            throw ValidationException.For("categoryId", "That category doesn't exist.");
    }

    private async Task<HashSet<Guid>> ValidateTagsAsync(IReadOnlyList<Guid> tagIds, CancellationToken ct)
    {
        var wanted = tagIds.ToHashSet();
        if (wanted.Count == 0) return wanted;
        var found = await db.Tags.Where(t => wanted.Contains(t.Id)).Select(t => t.Id).ToListAsync(ct);
        if (found.Count != wanted.Count) throw ValidationException.For("tagIds", "One or more tags don't exist.");
        return wanted;
    }

    private async Task<bool> IsActiveStaffAsync(Guid userId, CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        return await db.Users.AnyAsync(u => u.Id == userId && u.OrganizationId == orgId && u.IsActive &&
            db.UserRoles.Any(ur => ur.UserId == u.Id &&
                db.Roles.Any(r => r.Id == ur.RoleId && (r.Name == Roles.BusinessAdmin || r.Name == Roles.SupportAgent))), ct);
    }

    private async Task<IReadOnlyCollection<Guid>> StaffIdsAsync(CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        return await db.Users
            .Where(u => u.OrganizationId == orgId && u.IsActive &&
                        db.UserRoles.Any(ur => ur.UserId == u.Id &&
                            db.Roles.Any(r => r.Id == ur.RoleId && (r.Name == Roles.BusinessAdmin || r.Name == Roles.SupportAgent))))
            .Select(u => u.Id)
            .ToListAsync(ct);
    }

    /// <summary>Auto-assignment: the online agent with the fewest active tickets (any active agent as fallback).</summary>
    private async Task<Guid?> PickAgentAsync(CancellationToken ct)
    {
        var orgId = currentUser.RequireOrganizationId();
        var agents = await db.Users
            .Where(u => u.OrganizationId == orgId && u.IsActive &&
                        db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Roles.SupportAgent)))
            .Select(u => new
            {
                u.Id,
                Online = db.AgentAvailability.Any(a => a.UserId == u.Id && a.Status == AgentStatus.Online),
                Load = db.Tickets.Count(t => t.AssignedAgentId == u.Id && ActiveStatuses.Contains(t.Status))
            })
            .ToListAsync(ct);

        return agents.OrderByDescending(a => a.Online).ThenBy(a => a.Load).Select(a => (Guid?)a.Id).FirstOrDefault();
    }

    private async Task<List<FileUploadValidated>> ValidateFilesAsync(IReadOnlyList<FileUpload> files, CancellationToken ct)
    {
        if (files.Count > FileUploadRules.MaxFilesPerMessage)
            throw ValidationException.For("files", $"Attach at most {FileUploadRules.MaxFilesPerMessage} files.");
        var result = new List<FileUploadValidated>(files.Count);
        foreach (var file in files)
            result.Add(new FileUploadValidated(file, FileUploadRules.SafeFileName(file.FileName), await FileUploadRules.ValidateAsync(file, ct)));
        return result;
    }

    private sealed record FileUploadValidated(FileUpload File, string SafeName, string ContentType);

    private async Task<List<TicketAttachment>> StoreFilesAsync(Guid orgId, Guid ticketId, Guid? messageId,
        IReadOnlyList<FileUploadValidated> files, List<string> savedKeys, CancellationToken ct)
    {
        var uploaderId = currentUser.RequireUserId();
        var result = new List<TicketAttachment>();
        foreach (var f in files)
        {
            // Random key: user-supplied names never become paths.
            var key = $"{orgId:N}/tickets/{ticketId:N}/{Guid.NewGuid():N}{Path.GetExtension(f.SafeName).ToLowerInvariant()}";
            await using (var stream = f.File.OpenReadStream())
                await storage.SaveAsync(key, stream, ct);
            savedKeys.Add(key);
            result.Add(new TicketAttachment
            {
                OrganizationId = orgId, TicketId = ticketId, MessageId = messageId, FileName = f.SafeName,
                ContentType = f.ContentType, SizeBytes = f.File.Length, StorageKey = key, UploadedById = uploaderId
            });
        }
        return result;
    }

    private async Task DeleteFilesAsync(IEnumerable<string> keys)
    {
        foreach (var key in keys)
        {
            try { await storage.DeleteAsync(key); }
            catch (Exception ex) { logger.LogWarning(ex, "Could not remove orphaned upload {Key}", key); }
        }
    }

    // ================================================================ helpers: notifications & lookups

    private async Task NotifyAssignedAsync(Guid agentId, string reference, Ticket ticket, CancellationToken ct) =>
        await notifications.NotifyAsync(new NotificationRequest([agentId], NotificationType.TicketAssigned,
            $"{reference} was assigned to you", ticket.Subject, $"/tickets/{ticket.Id}"), ct);

    private async Task NotifyStatusChangedAsync(Ticket ticket, CancellationToken ct, bool sendToCustomer = true)
    {
        var reference = await ReferenceAsync(ticket, ct);
        var label = ticket.Status switch
        {
            TicketStatus.InProgress => "in progress",
            TicketStatus.Pending => "waiting for your reply",
            _ => ticket.Status.ToString().ToLowerInvariant()
        };
        var recipients = new List<Guid>();
        if (sendToCustomer) recipients.Add(ticket.CustomerId);
        if (ticket.AssignedAgentId is { } agent) recipients.Add(agent);

        await notifications.NotifyAsync(new NotificationRequest(recipients, NotificationType.TicketStatusChanged,
            $"{reference} is now {label}", ticket.Subject, $"/tickets/{ticket.Id}",
            SendEmail: ticket.Status is TicketStatus.Resolved or TicketStatus.Pending), ct);
    }

    private async Task<string> TicketPrefixAsync(CancellationToken ct) =>
        await db.OrganizationSettings.AsNoTracking().Select(s => s.TicketPrefix).FirstOrDefaultAsync(ct) ?? "SS";

    private async Task<string> ReferenceAsync(Ticket ticket, CancellationToken ct) =>
        $"{await TicketPrefixAsync(ct)}-{ticket.Number:D5}";

    private async Task<string?> UserNameAsync(Guid id, CancellationToken ct) =>
        await db.Users.Where(u => u.Id == id).Select(u => u.FirstName + " " + u.LastName).FirstOrDefaultAsync(ct);

    private async Task<string?> CategoryNameAsync(Guid? id, CancellationToken ct) =>
        id is null ? null : await db.TicketCategories.IgnoreQueryFilters([QueryFilters.SoftDelete])
            .Where(c => c.Id == id).Select(c => c.Name).FirstOrDefaultAsync(ct);

    private static string Preview(string body) => body.Length <= 160 ? body : body[..157] + "...";

    private static string? Truncate(string? value, int max) => value is null || value.Length <= max ? value : value[..max];
}
