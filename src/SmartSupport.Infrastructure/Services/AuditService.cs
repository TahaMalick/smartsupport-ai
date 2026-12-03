using System.Text.Json;
using SmartSupport.Application.Common.Interfaces;
using SmartSupport.Domain.Entities;
using SmartSupport.Infrastructure.Persistence;

namespace SmartSupport.Infrastructure.Services;

public sealed class AuditService(AppDbContext db, ICurrentUser currentUser, TimeProvider clock) : IAuditService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Record(string action, string? entityName = null, string? entityId = null, object? details = null,
        Guid? organizationId = null, Guid? userId = null)
    {
        var json = details is null ? null : JsonSerializer.Serialize(details, JsonOptions);
        if (json is { Length: > 4000 }) json = json[..4000];

        db.AuditLogs.Add(new AuditLog
        {
            OrganizationId = organizationId ?? currentUser.OrganizationId,
            UserId = userId ?? currentUser.UserId,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            DetailsJson = json,
            IpAddress = currentUser.IpAddress,
            UserAgent = currentUser.UserAgent is { Length: > 512 } ua ? ua[..512] : currentUser.UserAgent,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        });
    }
}
