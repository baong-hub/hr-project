using HR.Application.Common.Interfaces;
using HR.Application.Common.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace HR.Infrastructure.Services;

/// <summary>
/// Ưu tiên giá trị admin nhập trên phần mềm (bảng setting_configs, khoá toàn hệ thống SiteId = null);
/// trống/placeholder thì dùng IConfiguration (.env đã được ánh xạ khi khởi động).
/// Không cache: mỗi lần gửi mail/gọi AI đọc 1 dòng, để admin đổi key là có hiệu lực ngay, không cần khởi động lại.
/// </summary>
public class IntegrationSettings(
    IApplicationDbContext context,
    IConfiguration configuration,
    IEncryptionService encryptionService) : IIntegrationSettings
{
    public async Task<string?> GetAsync(string dbKey, string? configKey = null, CancellationToken cancellationToken = default)
    {
        var raw = await context.SettingConfigs
            .AsNoTracking()
            .Where(s => s.ConfigKey == dbKey && s.SiteId == null)
            .Select(s => s.ConfigValue)
            .FirstOrDefaultAsync(cancellationToken);

        if (!SystemConfigKeys.IsEmptyOrPlaceholder(raw))
        {
            // Bí mật được lưu dạng mã hoá; dữ liệu cũ còn dạng rõ thì Decrypt trả nguyên văn
            var value = SystemConfigKeys.IsSensitive(dbKey) ? encryptionService.Decrypt(raw!) : raw!;
            if (!SystemConfigKeys.IsEmptyOrPlaceholder(value)) return value.Trim();
        }

        var fallbackKey = configKey ?? (SystemConfigKeys.FallbackConfigKeys.TryGetValue(dbKey, out var mapped) ? mapped : null);
        var fallback = fallbackKey != null ? configuration[fallbackKey] : null;
        return SystemConfigKeys.IsEmptyOrPlaceholder(fallback) ? null : fallback!.Trim();
    }
}
