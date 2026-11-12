using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Common.Helpers;

public static class RoleLevelHelper
{
    /// <summary>
    /// Cấp vai trò cao nhất (số nhỏ nhất) của user, tính trên vai trò chính và các vai trò phụ (UserRoles).
    /// Giá trị này được ghi vào claim "minRoleLevel"; 0 = Super Admin nên tuyệt đối không được hard-code.
    /// </summary>
    public static async Task<int> GetMinRoleLevelAsync(this IApplicationDbContext context, User user, CancellationToken cancellationToken)
    {
        var extraMin = await context.UserRoles
            .Where(ur => ur.UserId == user.Id)
            .Select(ur => (int?)ur.Role.Level)
            .MinAsync(cancellationToken);

        return Math.Min(user.Role.Level, extraMin ?? int.MaxValue);
    }
}
