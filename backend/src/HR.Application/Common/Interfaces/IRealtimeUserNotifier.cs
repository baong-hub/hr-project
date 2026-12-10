namespace HR.Application.Common.Interfaces;

/// <summary>
/// Đẩy sự kiện realtime (SignalR /hubs/notifications) tới mọi thiết bị đang mở của user,
/// không lưu thành thông báo trong DB.
/// </summary>
public interface IRealtimeUserNotifier
{
    /// <summary>
    /// Báo quyền / vai trò của các user đã đổi: client tự refresh token, tải lại menu - không phải đăng nhập lại.
    /// Không ném lỗi (realtime chỉ là tín hiệu; token cũ vẫn bị từ chối và client tự refresh khi gặp 401).
    /// </summary>
    Task NotifyPermissionsChangedAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default);
}
