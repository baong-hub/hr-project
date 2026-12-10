using HR.Infrastructure.Security.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace HR.Infrastructure.Security;

/// <summary>
/// Policy-based Authorization theo Permission (RBAC): <c>[RequirePermission("job:manage")]</c> tương đương
/// <c>[Authorize(Policy = "Permission:job:manage")]</c>. Nhiều mã quyền = chỉ cần có MỘT trong số đó.
/// Policy do <see cref="PermissionPolicyProvider"/> sinh động, quyền được kiểm tra bởi
/// <see cref="PermissionAuthorizationHandler"/>: chưa đăng nhập -> 401, thiếu quyền -> 403.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public class RequirePermissionAttribute : AuthorizeAttribute
{
    public string[] Permissions { get; }

    public RequirePermissionAttribute(params string[] permissions)
    {
        if (permissions is null || permissions.Length == 0 || permissions.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("RequirePermission cần ít nhất một mã quyền hợp lệ.", nameof(permissions));

        Permissions = permissions;
        Policy = PermissionPolicyProvider.BuildPolicyName(permissions);
    }
}
