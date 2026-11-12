namespace HR.Application.Common.Interfaces;

/// <summary>
/// Đọc cấu hình tích hợp (AI, SMTP, Zalo, thanh toán): ưu tiên giá trị nhập trên trang Cấu hình hệ thống,
/// trống thì dùng file cấu hình (.env / appsettings). Khoá bí mật được giải mã tự động.
/// </summary>
public interface IIntegrationSettings
{
    /// <param name="dbKey">Khoá trong setting_configs (xem SystemConfigKeys).</param>
    /// <param name="configKey">Khoá IConfiguration dự phòng; null = dùng ánh xạ mặc định của SystemConfigKeys.</param>
    Task<string?> GetAsync(string dbKey, string? configKey = null, CancellationToken cancellationToken = default);
}
