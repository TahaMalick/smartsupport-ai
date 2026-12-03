using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SmartSupport.Application.Common.Exceptions;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Common;
using SmartSupport.Domain.Entities;

namespace SmartSupport.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Runs on every SaveChanges:
/// - stamps CreatedAt/UpdatedAt (UTC),
/// - stamps OrganizationId on new tenant rows from the authenticated tenant,
/// - rejects inserts/updates/deletes that touch another tenant's rows (write-side isolation;
///   the query filters provide read-side isolation),
/// - converts deletes of ISoftDelete entities into soft deletes.
/// </summary>
public sealed class AuditableEntityInterceptor(ITenantProvider tenantProvider, TimeProvider clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is null) return;

        var now = clock.GetUtcNow().UtcDateTime;
        var tenantId = tenantProvider.TenantId;

        foreach (var entry in context.ChangeTracker.Entries().ToList())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached) continue;

            switch (entry.Entity)
            {
                case ITenantEntity tenantEntity:
                    EnforceTenant(entry, tenantEntity, tenantId);
                    break;
                case ApplicationUser user:
                    EnforceUserTenant(entry, user, tenantId);
                    break;
            }

            if (entry is { State: EntityState.Deleted, Entity: ISoftDelete softDelete })
            {
                entry.State = EntityState.Modified;
                softDelete.IsDeleted = true;
                softDelete.DeletedAt = now;
            }

            if (entry.Entity is IAuditable auditable)
            {
                if (entry.State == EntityState.Added)
                {
                    if (auditable.CreatedAt == default) auditable.CreatedAt = now;
                }
                else if (entry.State == EntityState.Modified)
                {
                    auditable.UpdatedAt = now;
                    entry.Property(nameof(IAuditable.CreatedAt)).IsModified = false;
                }
            }
        }
    }

    private static void EnforceTenant(EntityEntry entry, ITenantEntity entity, Guid? tenantId)
    {
        if (entry.State == EntityState.Added)
        {
            if (entity.OrganizationId == Guid.Empty)
            {
                entity.OrganizationId = tenantId
                    ?? throw new TenantViolationException(
                        $"Cannot create {entry.Metadata.ClrType.Name} without an organization context.");
            }
            else if (tenantId is not null && entity.OrganizationId != tenantId)
            {
                throw new TenantViolationException("Cannot create data for another organization.");
            }
            return;
        }

        var organizationProperty = entry.Property(nameof(ITenantEntity.OrganizationId));
        if (organizationProperty.IsModified &&
            !Equals(organizationProperty.OriginalValue, organizationProperty.CurrentValue))
            throw new TenantViolationException("The organization of an existing record cannot be changed.");

        if (tenantId is not null && (Guid?)organizationProperty.OriginalValue != tenantId)
            throw new TenantViolationException("Cannot modify data belonging to another organization.");
    }

    private static void EnforceUserTenant(EntityEntry entry, ApplicationUser user, Guid? tenantId)
    {
        if (tenantId is null) return; // anonymous flows (login, invite acceptance) and Super Admin

        var original = entry.State == EntityState.Added
            ? user.OrganizationId
            : (Guid?)entry.Property(nameof(ApplicationUser.OrganizationId)).OriginalValue;

        if (original != tenantId || user.OrganizationId != tenantId)
            throw new TenantViolationException("Cannot modify users of another organization.");
    }
}
