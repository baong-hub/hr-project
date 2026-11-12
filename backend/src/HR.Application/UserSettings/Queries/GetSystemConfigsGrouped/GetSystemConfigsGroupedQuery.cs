using HR.Application.Common.Interfaces;
using HR.Application.Common.Settings;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace HR.Application.UserSettings.Queries.GetSystemConfigsGrouped;

/// <param name="ConfigValue">Khoá bí mật: luôn rỗng (đã lưu thì xem <paramref name="HasValue"/>), không bao giờ trả giá trị thật.</param>
/// <param name="IsSecret">Ô nhập dạng mật khẩu, mã hoá khi lưu.</param>
/// <param name="HasValue">Đã nhập giá trị trên phần mềm (đang được ưu tiên dùng).</param>
/// <param name="HasFileFallback">File cấu hình (.env/appsettings) có giá trị dự phòng khi ô này để trống.</param>
public record SystemConfigDto(
    int Id,
    string ConfigKey,
    string ConfigValue,
    string? Group,
    string? Description,
    DateTime UpdatedAt,
    bool IsSecret = false,
    bool HasValue = false,
    bool HasFileFallback = false
);

public record SystemConfigGroupDto(
    string GroupName,
    List<SystemConfigDto> Items
);

public record GetSystemConfigsGroupedQuery() : IRequest<List<SystemConfigGroupDto>>;

public class GetSystemConfigsGroupedQueryHandler(IApplicationDbContext context, IConfiguration configuration)
    : IRequestHandler<GetSystemConfigsGroupedQuery, List<SystemConfigGroupDto>>
{
    private static readonly string[] GroupOrder = ["System", "SMTP", "AI", "Zalo ZNS", "Thanh toán"];

    public async Task<List<SystemConfigGroupDto>> Handle(GetSystemConfigsGroupedQuery request, CancellationToken cancellationToken)
    {
        var rows = await context.SettingConfigs
            .AsNoTracking()
            .Where(s => s.SiteId == null)
            .OrderBy(s => s.Group)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

        var allConfigs = rows.Select(s =>
        {
            var isSecret = SystemConfigKeys.IsSensitive(s.ConfigKey);
            var hasValue = !SystemConfigKeys.IsEmptyOrPlaceholder(s.ConfigValue);
            var hasFallback = SystemConfigKeys.FallbackConfigKeys.TryGetValue(s.ConfigKey, out var fileKey)
                              && !SystemConfigKeys.IsEmptyOrPlaceholder(configuration[fileKey]);
            return new SystemConfigDto(
                s.Id,
                s.ConfigKey,
                isSecret ? string.Empty : (hasValue ? s.ConfigValue : string.Empty),
                string.IsNullOrWhiteSpace(s.Group) ? "Khác" : s.Group,
                s.Description,
                s.UpdatedAt,
                isSecret,
                hasValue,
                hasFallback);
        }).ToList();

        return allConfigs
            .GroupBy(c => c.Group ?? "Khác")
            .Select(g => new SystemConfigGroupDto(g.Key, g.ToList()))
            .OrderBy(g => Array.IndexOf(GroupOrder, g.GroupName) is var i && i >= 0 ? i : GroupOrder.Length)
            .ThenBy(g => g.GroupName)
            .ToList();
    }
}
