using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.Common.Settings;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.UserSettings.Commands.UpdateSystemConfigs;

/// <param name="Clear">Xoá giá trị đã lưu trên phần mềm để quay về dùng file cấu hình (.env/appsettings).</param>
public record UpdateSystemConfigItemDto(string ConfigKey, string ConfigValue, bool Clear = false);

public record UpdateSystemConfigsCommand(List<UpdateSystemConfigItemDto> Items) : IRequest<ApiResponse<Dictionary<string, string>>>;

public class UpdateSystemConfigsCommandHandler(
    IApplicationDbContext context,
    IEncryptionService encryptionService,
    ISettingService settingService)
    : IRequestHandler<UpdateSystemConfigsCommand, ApiResponse<Dictionary<string, string>>>
{
    public async Task<ApiResponse<Dictionary<string, string>>> Handle(UpdateSystemConfigsCommand request, CancellationToken cancellationToken)
    {
        if (request.Items == null || request.Items.Count == 0)
        {
            return ApiResponse<Dictionary<string, string>>.Fail("INVALID_INPUT", "Danh sách cấu hình gửi lên không hợp lệ.");
        }

        var keys = request.Items.Select(i => i.ConfigKey).ToList();
        var existingConfigs = await context.SettingConfigs
            .Where(s => keys.Contains(s.ConfigKey) && s.SiteId == null)
            .ToListAsync(cancellationToken);

        var now = DateTime.Now;
        foreach (var item in request.Items)
        {
            var config = existingConfigs.FirstOrDefault(c => c.ConfigKey == item.ConfigKey);
            if (config == null) continue; // chỉ sửa khoá đã khai báo, không cho tạo khoá tuỳ ý

            var value = (item.ConfigValue ?? string.Empty).Trim();
            if (item.Clear)
            {
                config.ConfigValue = string.Empty;
                config.UpdatedAt = now;
            }
            else if (SystemConfigKeys.IsSensitive(item.ConfigKey))
            {
                // Ô bí mật để trống / giữ "******" = không đổi giá trị đang lưu
                if (!SystemConfigKeys.IsEmptyOrPlaceholder(value))
                {
                    if (item.ConfigKey == SystemConfigKeys.SmtpPassword) value = value.Replace(" ", string.Empty); // App Password Gmail hay dán kèm dấu cách
                    config.ConfigValue = encryptionService.Encrypt(value);
                    config.UpdatedAt = now;
                }
            }
            else
            {
                config.ConfigValue = value;
                config.UpdatedAt = now;
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        settingService.ClearCache(); // giá trị mới có hiệu lực ngay

        var allConfigs = await context.SettingConfigs
            .AsNoTracking()
            .Where(s => s.SiteId == null)
            .ToDictionaryAsync(
                s => s.ConfigKey,
                s => SystemConfigKeys.IsSensitive(s.ConfigKey)
                    ? (SystemConfigKeys.IsEmptyOrPlaceholder(s.ConfigValue) ? string.Empty : SystemConfigKeys.MaskedValue)
                    : s.ConfigValue,
                cancellationToken);

        return ApiResponse<Dictionary<string, string>>.Ok(allConfigs);
    }
}
