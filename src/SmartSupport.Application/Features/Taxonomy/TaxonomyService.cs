using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Application.Common.Validation;
using SmartSupport.Domain.Entities;
using SmartSupport.Domain.Enums;

namespace SmartSupport.Application.Features.Taxonomy;

public sealed record CategoryDto(Guid Id, string Name, string? Description, string? Color, int TicketCount);
public sealed record UpsertCategoryRequest(string Name, string? Description, string? Color);

public sealed record TagAdminDto(Guid Id, string Name, string? Color, int TicketCount);
public sealed record UpsertTagRequest(string Name, string? Color);

public sealed record SlaPolicyDto(TicketPriority Priority, int FirstResponseMinutes, int ResolutionMinutes);
public sealed record UpdateSlaPoliciesRequest(IReadOnlyList<SlaPolicyDto> Policies);

public sealed class UpsertCategoryRequestValidator : AbstractValidator<UpsertCategoryRequest>
{
    public UpsertCategoryRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Description).MaximumLength(256);
        RuleFor(x => x.Color).HexColor().When(x => !string.IsNullOrEmpty(x.Color));
    }
}

public sealed class UpsertTagRequestValidator : AbstractValidator<UpsertTagRequest>
{
    public UpsertTagRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(40)
            .Matches("^[a-z0-9][a-z0-9 _-]*$").WithMessage("Use lowercase letters, digits, spaces, hyphens or underscores.");
        RuleFor(x => x.Color).HexColor().When(x => !string.IsNullOrEmpty(x.Color));
    }
}

public sealed class UpdateSlaPoliciesRequestValidator : AbstractValidator<UpdateSlaPoliciesRequest>
{
    public UpdateSlaPoliciesRequestValidator()
    {
        RuleFor(x => x.Policies).NotNull()
            .Must(p => p.Select(x => x.Priority).Distinct().Count() == p.Count).WithMessage("Each priority can appear only once.");
        RuleForEach(x => x.Policies).ChildRules(p =>
        {
            p.RuleFor(x => x.Priority).IsInEnum();
            p.RuleFor(x => x.FirstResponseMinutes).InclusiveBetween(5, 60 * 24 * 14);
            p.RuleFor(x => x.ResolutionMinutes).InclusiveBetween(15, 60 * 24 * 60)
                .GreaterThanOrEqualTo(x => x.FirstResponseMinutes).WithMessage("Resolution target can't be shorter than the first response target.");
        });
    }
}

/// <summary>Ticket categories, tags and SLA targets for the caller's organization.</summary>
public interface ITaxonomyService
{
    Task<IReadOnlyList<CategoryDto>> ListCategoriesAsync(CancellationToken ct = default);
    Task<CategoryDto> CreateCategoryAsync(UpsertCategoryRequest request, CancellationToken ct = default);
    Task<CategoryDto> UpdateCategoryAsync(Guid id, UpsertCategoryRequest request, CancellationToken ct = default);
    Task DeleteCategoryAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<TagAdminDto>> ListTagsAsync(CancellationToken ct = default);
    Task<TagAdminDto> CreateTagAsync(UpsertTagRequest request, CancellationToken ct = default);
    Task<TagAdminDto> UpdateTagAsync(Guid id, UpsertTagRequest request, CancellationToken ct = default);
    Task DeleteTagAsync(Guid id, CancellationToken ct = default);

    Task<IReadOnlyList<SlaPolicyDto>> ListSlaPoliciesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<SlaPolicyDto>> UpdateSlaPoliciesAsync(UpdateSlaPoliciesRequest request, CancellationToken ct = default);
}

internal sealed class TaxonomyService(IApplicationDbContext db, ICurrentUser currentUser, IAuditService audit) : ITaxonomyService
{
    // ---------------------------------------------------------------- categories

    public async Task<IReadOnlyList<CategoryDto>> ListCategoriesAsync(CancellationToken ct = default) =>
        await db.TicketCategories.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.Name, c.Description, c.Color, db.Tickets.Count(t => t.CategoryId == c.Id)))
            .ToListAsync(ct);

    public async Task<CategoryDto> CreateCategoryAsync(UpsertCategoryRequest request, CancellationToken ct = default)
    {
        var name = request.Name.Trim();
        await EnsureUniqueCategoryAsync(name, null, ct);
        var category = new TicketCategory { Name = name, Description = Clean(request.Description), Color = Clean(request.Color) };
        db.TicketCategories.Add(category);
        await db.SaveChangesAsync(ct);
        return new CategoryDto(category.Id, category.Name, category.Description, category.Color, 0);
    }

    public async Task<CategoryDto> UpdateCategoryAsync(Guid id, UpsertCategoryRequest request, CancellationToken ct = default)
    {
        var category = await db.TicketCategories.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw NotFoundException.For("Category", id);
        var name = request.Name.Trim();
        await EnsureUniqueCategoryAsync(name, id, ct);
        category.Name = name;
        category.Description = Clean(request.Description);
        category.Color = Clean(request.Color);
        await db.SaveChangesAsync(ct);
        return new CategoryDto(category.Id, category.Name, category.Description, category.Color,
            await db.Tickets.CountAsync(t => t.CategoryId == id, ct));
    }

    public async Task DeleteCategoryAsync(Guid id, CancellationToken ct = default)
    {
        var category = await db.TicketCategories.FirstOrDefaultAsync(c => c.Id == id, ct) ?? throw NotFoundException.For("Category", id);
        db.TicketCategories.Remove(category); // soft delete: existing tickets keep their history
        audit.Record("category.deleted", nameof(TicketCategory), id.ToString(), new { category.Name });
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- tags

    public async Task<IReadOnlyList<TagAdminDto>> ListTagsAsync(CancellationToken ct = default) =>
        await db.Tags.AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new TagAdminDto(t.Id, t.Name, t.Color, db.TicketTags.Count(tt => tt.TagId == t.Id)))
            .ToListAsync(ct);

    public async Task<TagAdminDto> CreateTagAsync(UpsertTagRequest request, CancellationToken ct = default)
    {
        var name = request.Name.Trim().ToLowerInvariant();
        await EnsureUniqueTagAsync(name, null, ct);
        var tag = new Tag { Name = name, Color = Clean(request.Color) };
        db.Tags.Add(tag);
        await db.SaveChangesAsync(ct);
        return new TagAdminDto(tag.Id, tag.Name, tag.Color, 0);
    }

    public async Task<TagAdminDto> UpdateTagAsync(Guid id, UpsertTagRequest request, CancellationToken ct = default)
    {
        var tag = await db.Tags.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw NotFoundException.For("Tag", id);
        var name = request.Name.Trim().ToLowerInvariant();
        await EnsureUniqueTagAsync(name, id, ct);
        tag.Name = name;
        tag.Color = Clean(request.Color);
        await db.SaveChangesAsync(ct);
        return new TagAdminDto(tag.Id, tag.Name, tag.Color, await db.TicketTags.CountAsync(tt => tt.TagId == id, ct));
    }

    public async Task DeleteTagAsync(Guid id, CancellationToken ct = default)
    {
        var tag = await db.Tags.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw NotFoundException.For("Tag", id);
        db.TicketTags.RemoveRange(await db.TicketTags.Where(tt => tt.TagId == id).ToListAsync(ct));
        db.Tags.Remove(tag);
        audit.Record("tag.deleted", nameof(Tag), id.ToString(), new { tag.Name });
        await db.SaveChangesAsync(ct);
    }

    // ---------------------------------------------------------------- SLA

    public async Task<IReadOnlyList<SlaPolicyDto>> ListSlaPoliciesAsync(CancellationToken ct = default)
    {
        var policies = await db.SlaPolicies.AsNoTracking().ToListAsync(ct);
        return Enum.GetValues<TicketPriority>()
            .OrderByDescending(p => p)
            .Select(p => policies.FirstOrDefault(x => x.Priority == p) is { } s
                ? new SlaPolicyDto(p, s.FirstResponseMinutes, s.ResolutionMinutes)
                : new SlaPolicyDto(p, 0, 0))
            .Where(p => p.FirstResponseMinutes > 0)
            .ToList();
    }

    public async Task<IReadOnlyList<SlaPolicyDto>> UpdateSlaPoliciesAsync(UpdateSlaPoliciesRequest request, CancellationToken ct = default)
    {
        var existing = await db.SlaPolicies.ToListAsync(ct);
        foreach (var p in request.Policies)
        {
            var policy = existing.FirstOrDefault(x => x.Priority == p.Priority);
            if (policy is null)
            {
                policy = new SlaPolicy { Priority = p.Priority };
                db.SlaPolicies.Add(policy);
            }
            policy.FirstResponseMinutes = p.FirstResponseMinutes;
            policy.ResolutionMinutes = p.ResolutionMinutes;
        }
        audit.Record("sla.updated", nameof(SlaPolicy), currentUser.OrganizationId?.ToString(), request.Policies);
        await db.SaveChangesAsync(ct);
        return await ListSlaPoliciesAsync(ct);
    }

    // ---------------------------------------------------------------- helpers

    private async Task EnsureUniqueCategoryAsync(string name, Guid? exceptId, CancellationToken ct)
    {
        if (await db.TicketCategories.AnyAsync(c => c.Name.ToLower() == name.ToLower() && c.Id != exceptId, ct))
            throw ValidationException.For("name", "A category with this name already exists.");
    }

    private async Task EnsureUniqueTagAsync(string name, Guid? exceptId, CancellationToken ct)
    {
        if (await db.Tags.AnyAsync(t => t.Name == name && t.Id != exceptId, ct))
            throw ValidationException.For("name", "A tag with this name already exists.");
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
