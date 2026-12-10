using HR.Application.Common.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;

namespace HR.Infrastructure.Security.Authorization;

/// <summary>
/// Kiểm tra Permission động (RBAC): quyền được tra theo vai trò của người dùng qua <see cref="ICurrentUserService.HasPermission"/>
/// (claim "permission" trong JWT, alias mã quyền, rồi fallback bảng user_permissions trong DB).
/// Nhờ vậy thêm/bớt quyền cho một vai trò trong DB không cần sửa code hay build lại ứng dụng.
/// </summary>
public sealed class PermissionAuthorizationHandler(
    ICurrentUserService currentUserService,
    ILogger<PermissionAuthorizationHandler> logger)
    : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        // Chưa xác thực: để requirement thất bại -> middleware trả 401 (Challenge), không phải 403.
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return Task.CompletedTask;
        }

        if (requirement.Permissions.Any(currentUserService.HasPermission))
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        logger.LogWarning(
            "Từ chối truy cập: user {UserId} thiếu quyền {Permissions}",
            currentUserService.UserId,
            string.Join(" | ", requirement.Permissions));

        return Task.CompletedTask;
    }
}
