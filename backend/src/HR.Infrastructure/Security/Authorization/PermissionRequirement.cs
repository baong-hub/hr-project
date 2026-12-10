using Microsoft.AspNetCore.Authorization;

namespace HR.Infrastructure.Security.Authorization;

/// <summary>
/// Yêu cầu phân quyền theo Permission (RBAC): người dùng phải có ÍT NHẤT MỘT trong các mã quyền
/// <see cref="Permissions"/> (quan hệ OR, ví dụ <c>[RequirePermission("job:apply", "job:manage")]</c>).
/// </summary>
public sealed class PermissionRequirement : IAuthorizationRequirement
{
    public IReadOnlyList<string> Permissions { get; }

    public PermissionRequirement(IEnumerable<string> permissions)
    {
        Permissions = permissions
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (Permissions.Count == 0)
            throw new ArgumentException("Cần ít nhất một mã quyền.", nameof(permissions));
    }

    public override string ToString() => $"PermissionRequirement: {string.Join(" | ", Permissions)}";
}
