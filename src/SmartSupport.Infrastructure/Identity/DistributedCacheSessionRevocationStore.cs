using Microsoft.Extensions.Caching.Distributed;
using SmartSupport.Application.Common.Interfaces;

namespace SmartSupport.Infrastructure.Identity;

/// <summary>
/// Remembers revoked session ids for as long as an access token from that session could still be
/// valid. The JWT bearer handler rejects tokens whose "sid" is in this list.
/// </summary>
public sealed class DistributedCacheSessionRevocationStore(IDistributedCache cache, ITokenService tokens)
    : ISessionRevocationStore
{
    private static string Key(Guid sessionId) => $"revoked-session:{sessionId:N}";

    public Task RevokeAsync(Guid sessionId, CancellationToken ct = default) =>
        cache.SetStringAsync(Key(sessionId), "1", new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = tokens.AccessTokenLifetime + TimeSpan.FromMinutes(1)
        }, ct);

    public async Task<bool> IsRevokedAsync(Guid sessionId, CancellationToken ct = default) =>
        await cache.GetStringAsync(Key(sessionId), ct) is not null;
}
