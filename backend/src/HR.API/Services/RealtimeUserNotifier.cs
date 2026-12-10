using HR.API.Hubs;
using HR.Application.Common.Interfaces;
using Microsoft.AspNetCore.SignalR;

namespace HR.API.Services;

/// <summary>
/// Gửi sự kiện realtime qua /hubs/notifications tới mọi kết nối (mọi máy, mọi tab) của user.
/// Client nhận "PermissionsChanged" thì refresh token, tải lại menu và báo "Quyền của bạn vừa được cập nhật".
/// </summary>
public class RealtimeUserNotifier(IHubContext<NotificationHub> notificationHub, ILogger<RealtimeUserNotifier> logger)
    : IRealtimeUserNotifier
{
    public const string PermissionsChangedEvent = "PermissionsChanged";

    public async Task NotifyPermissionsChangedAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0) return;
        try
        {
            await notificationHub.Clients
                .Users(userIds.Select(id => id.ToString()).ToList())
                .SendAsync(PermissionsChangedEvent, new { changedAt = DateTime.UtcNow }, cancellationToken);
        }
        catch (Exception ex)
        {
            // Chỉ là tín hiệu: client vẫn tự refresh khi gặp 401 permissions-changed
            logger.LogWarning(ex, "Không gửi được sự kiện {Event} tới {Count} user", PermissionsChangedEvent, userIds.Count);
        }
    }
}
