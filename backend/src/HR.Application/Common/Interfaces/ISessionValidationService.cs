using System.Threading;
using System.Threading.Tasks;

namespace HR.Application.Common.Interfaces;

/// <summary>Trạng thái phiên dùng khi xác thực access token: bị thu hồi chưa, phiên bản quyền hiện tại.</summary>
public sealed record SessionState(bool IsRevoked, int PermissionsVersion);

public interface ISessionValidationService
{
    Task<bool> IsSessionRevokedAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Trạng thái phiên (cache ngắn); null khi không tìm thấy phiên.</summary>
    Task<SessionState?> GetSessionStateAsync(string sessionId, CancellationToken cancellationToken = default);

    void InvalidateSessionCache(string sessionId);
}
