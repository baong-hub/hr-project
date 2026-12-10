using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace HR.Infrastructure.Services;

public class SessionValidationService(IServiceScopeFactory scopeFactory, IMemoryCache cache) : ISessionValidationService
{
    private const string CachePrefix = "session_state_";
    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(2);

    public async Task<bool> IsSessionRevokedAsync(string sessionId, CancellationToken cancellationToken = default)
        => (await GetSessionStateAsync(sessionId, cancellationToken))?.IsRevoked ?? false;

    public async Task<SessionState?> GetSessionStateAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(sessionId)) return null;

        var cacheKey = CachePrefix + sessionId;
        if (cache.TryGetValue<SessionState?>(cacheKey, out var cached))
        {
            return cached;
        }

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();

        var session = await db.UserSessions
            .FirstOrDefaultAsync(x => x.SessionId == sessionId, cancellationToken);

        if (session == null)
        {
            return null;
        }

        var now = DateTime.Now;
        if (session.ExpiresAt <= now)
        {
            session.IsRevoked = true;
            session.RevokedAt = now;
            session.UpdatedAt = now;
            await db.SaveChangesAsync(cancellationToken);

            var expired = new SessionState(true, session.PermissionsVersion);
            cache.Set(cacheKey, expired, CacheDuration);
            return expired;
        }

        if (session.LastActiveAt < now.AddMinutes(-5))
        {
            session.LastActiveAt = now;
            session.UpdatedAt = now;
            await db.SaveChangesAsync(cancellationToken);
        }

        var state = new SessionState(session.IsRevoked, session.PermissionsVersion);
        cache.Set(cacheKey, state, CacheDuration);
        return state;
    }

    public void InvalidateSessionCache(string sessionId)
    {
        if (string.IsNullOrEmpty(sessionId)) return;
        cache.Remove(CachePrefix + sessionId);
    }
}
