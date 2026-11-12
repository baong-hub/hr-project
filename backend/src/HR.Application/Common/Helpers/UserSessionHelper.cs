using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Common.Helpers;

/// <summary>
/// Phiên đăng nhập gắn với access token qua claim "sid": khi phiên bị thu hồi (đăng xuất, đổi mật khẩu,
/// khóa tài khoản, admin thu hồi) thì access token còn hạn cũng bị từ chối ngay (JwtBearer OnTokenValidated).
/// </summary>
public static class UserSessionHelper
{
    public static UserSession StartSession(this IApplicationDbContext context, ICurrentUserService currentUser,
        int userId, string refreshToken, DateTime refreshExpiresAtUtc)
    {
        var userAgent = currentUser.UserAgent;
        var session = new UserSession
        {
            SessionId = Guid.NewGuid().ToString("N"),
            UserId = userId,
            RefreshToken = refreshToken,
            IpAddress = Truncate(currentUser.ClientIp, 64),
            Browser = Truncate(userAgent, 512),
            DeviceName = Truncate(DescribeDevice(userAgent), 255),
            LastActiveAt = DateTime.Now,
            ExpiresAt = refreshExpiresAtUtc.ToLocalTime()
        };
        context.UserSessions.Add(session);
        return session;
    }

    /// <summary>Thu hồi mọi phiên và refresh token của user (đổi / reset mật khẩu, khóa, xóa tài khoản).</summary>
    public static async Task RevokeAllSessionsAsync(this IApplicationDbContext context, ISessionValidationService? sessionValidation,
        int userId, int? revokedBy, CancellationToken cancellationToken, string? exceptSessionId = null)
    {
        var now = DateTime.Now;
        var sessions = await context.UserSessions
            .Where(s => s.UserId == userId && !s.IsRevoked && s.SessionId != exceptSessionId)
            .ToListAsync(cancellationToken);
        foreach (var s in sessions)
        {
            s.IsRevoked = true;
            s.RevokedAt = now;
            s.RevokedBy = revokedBy;
            sessionValidation?.InvalidateSessionCache(s.SessionId);
        }

        // Giữ refresh token của phiên hiện tại (vd. user tự đổi mật khẩu thì không bị đá khỏi chính tab đang dùng)
        var keepRefreshToken = exceptSessionId == null
            ? null
            : await context.UserSessions.Where(s => s.SessionId == exceptSessionId).Select(s => s.RefreshToken).FirstOrDefaultAsync(cancellationToken);
        var tokens = await context.RefreshTokens
            .Where(t => t.UserId == userId && !t.IsRevoked && t.Token != keepRefreshToken)
            .ToListAsync(cancellationToken);
        foreach (var t in tokens) t.IsRevoked = true;
    }

    private static string? DescribeDevice(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return null;
        var os = userAgent.Contains("Windows") ? "Windows"
            : userAgent.Contains("iPhone") || userAgent.Contains("iPad") ? "iOS"
            : userAgent.Contains("Android") ? "Android"
            : userAgent.Contains("Mac OS") ? "macOS"
            : userAgent.Contains("Linux") ? "Linux" : "Khác";
        var browser = userAgent.Contains("Edg/") ? "Edge"
            : userAgent.Contains("Chrome/") ? "Chrome"
            : userAgent.Contains("Firefox/") ? "Firefox"
            : userAgent.Contains("Safari/") ? "Safari" : "Trình duyệt khác";
        return $"{browser} trên {os}";
    }

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) || value.Length <= max ? value : value[..max];
}
