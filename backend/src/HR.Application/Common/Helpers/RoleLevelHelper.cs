using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Common.Helpers;

public static class RoleLevelHelper
{
    /// <summary>Cấp thấp nhất (ít quyền nhất) — dùng khi user không còn vai trò nào đang kích hoạt.</summary>
    public const int LowestLevel = 5;

    /// <summary>
    /// Cấp vai trò cao nhất (số nhỏ nhất) của user, tính trên vai trò chính và các vai trò phụ (UserRoles)
    /// ĐANG KÍCH HOẠT (Hierarchical RBAC: vai trò đã bị vô hiệu hoá không còn cấp quyền).
    /// Giá trị này được ghi vào claim "minRoleLevel"; 0 = Super Admin nên tuyệt đối không được hard-code.
    /// </summary>
    public static async Task<int> GetMinRoleLevelAsync(this IApplicationDbContext context, User user, CancellationToken cancellationToken)
    {
        var roleIds = await context.GetActiveRoleIdsAsync(user, cancellationToken);
        var min = await context.Roles
            .Where(r => roleIds.Contains(r.Id))
            .Select(r => (int?)r.Level)
            .MinAsync(cancellationToken);

        return min ?? LowestLevel;
    }
}
