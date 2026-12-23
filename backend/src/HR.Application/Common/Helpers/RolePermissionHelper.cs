using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Common.Helpers;

/// <summary>
/// Nguồn dữ liệu duy nhất cho quyền hiệu lực của một user (RBAC: User N-N Role N-N Permission).
/// Vai trò của user = vai trò chính (users.role_id) + các vai trò trong user_roles; chỉ tính vai trò
/// và quyền đang kích hoạt, để vô hiệu hoá một vai trò là thu hồi quyền ngay ở lần đăng nhập/refresh kế tiếp.
/// </summary>
public static class RolePermissionHelper
{
    /// <summary>Id các vai trò ĐANG KÍCH HOẠT của user (vai trò chính + vai trò phụ).</summary>
    public static async Task<List<int>> GetActiveRoleIdsAsync(this IApplicationDbContext context, User user, CancellationToken cancellationToken)
    {
        var roleIds = await context.UserRoles
            .Where(ur => ur.UserId == user.Id)
            .Select(ur => ur.RoleId)
            .ToListAsync(cancellationToken);
        roleIds.Add(user.RoleId);

        return await context.Roles
            .Where(r => roleIds.Contains(r.Id) && r.IsActive)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// [BUG-RBAC-11] Các chi nhánh user được truy cập (site chính + user_sites), dùng cho claim "allowedSites".
    /// Trước đây token luôn mang allowedSites rỗng nên người có phạm vi SITE không thấy dữ liệu của chính site mình.
    /// </summary>
    public static async Task<List<int>> GetAllowedSiteIdsAsync(this IApplicationDbContext context, User user, CancellationToken cancellationToken)
    {
        var siteIds = await context.UserSites
            .Where(us => us.UserId == user.Id)
            .Select(us => us.SiteId)
            .ToListAsync(cancellationToken);
        if (user.SiteId > 0 && !siteIds.Contains(user.SiteId)) siteIds.Insert(0, user.SiteId);
        return siteIds.Distinct().ToList();
    }

    /// <summary>Tên các vai trò đang kích hoạt của user, vai trò chính đứng đầu (claim Role trong JWT).</summary>
    public static async Task<List<string>> GetActiveRoleNamesAsync(this IApplicationDbContext context, User user, CancellationToken cancellationToken)
    {
        var roleIds = await context.GetActiveRoleIdsAsync(user, cancellationToken);
        var roles = await context.Roles
            .Where(r => roleIds.Contains(r.Id))
            .Select(r => new { r.Id, r.Name })
            .ToListAsync(cancellationToken);

        return roles
            .OrderBy(r => r.Id == user.RoleId ? 0 : 1)
            .ThenBy(r => r.Name)
            .Select(r => r.Name)
            .ToList();
    }

    /// <summary>Mã quyền hiệu lực (hợp các quyền của mọi vai trò đang kích hoạt), dùng cho claim "permission".</summary>
    public static async Task<List<string>> GetEffectivePermissionCodesAsync(this IApplicationDbContext context, User user, CancellationToken cancellationToken)
    {
        var roleIds = await context.GetActiveRoleIdsAsync(user, cancellationToken);

        return await context.RolePermissions
            .Where(rp => roleIds.Contains(rp.RoleId) && rp.Permission.IsActive)
            .Select(rp => rp.Permission.Code)
            .Distinct()
            .OrderBy(code => code)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Dựng lại user_permissions kế thừa từ vai trò (IsCustom = false) theo các vai trò đang kích hoạt của user.
    /// Quyền gán riêng cho user (IsCustom = true) được giữ nguyên. Không gọi SaveChanges.
    /// </summary>
    public static async Task RebuildUserPermissionsAsync(this IApplicationDbContext context, int userId,
        IReadOnlyCollection<int> roleIds, CancellationToken cancellationToken)
    {
        var activeRoleIds = await context.Roles
            .Where(r => roleIds.Contains(r.Id) && r.IsActive)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);

        var inherited = await context.UserPermissions
            .Where(up => up.UserId == userId && !up.IsCustom)
            .ToListAsync(cancellationToken);
        context.UserPermissions.RemoveRange(inherited);

        var customKeys = (await context.UserPermissions
                .Where(up => up.UserId == userId && up.IsCustom)
                .Select(up => new { up.PermissionId, up.DataScope })
                .ToListAsync(cancellationToken))
            .Select(x => (x.PermissionId, x.DataScope))
            .ToHashSet();

        var rolePermissions = await context.RolePermissions
            .Where(rp => activeRoleIds.Contains(rp.RoleId))
            .ToListAsync(cancellationToken);

        var toAssign = rolePermissions
            .GroupBy(rp => rp.PermissionId)
            .Select(g => new UserPermission
            {
                UserId = userId,
                PermissionId = g.Key,
                DataScope = g.Min(rp => rp.DataScope), // phạm vi rộng nhất (ALL < SITE < OWN)
                IsCustom = false
            })
            .Where(up => !customKeys.Contains((up.PermissionId, up.DataScope)));

        context.UserPermissions.AddRange(toAssign);
    }
}
