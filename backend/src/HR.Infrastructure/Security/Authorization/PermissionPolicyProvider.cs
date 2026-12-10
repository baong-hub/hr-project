using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace HR.Infrastructure.Security.Authorization;

/// <summary>
/// Sinh Policy động cho mọi mã quyền: tên policy dạng <c>Permission:job:apply|job:manage</c>
/// (xem <see cref="RequirePermissionAttribute"/>). Không cần khai báo từng policy trong Program.cs
/// (RBAC - Permission động), các policy khác vẫn đi qua provider mặc định.
/// </summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : IAuthorizationPolicyProvider
{
    public const string PolicyPrefix = "Permission:";
    public const char Separator = '|';

    private readonly DefaultAuthorizationPolicyProvider _fallback = new(options);

    public static string BuildPolicyName(IEnumerable<string> permissions)
        => PolicyPrefix + string.Join(Separator, permissions);

    public static bool TryParsePolicyName(string? policyName, out string[] permissions)
    {
        permissions = [];
        if (string.IsNullOrWhiteSpace(policyName) || !policyName.StartsWith(PolicyPrefix, StringComparison.Ordinal))
            return false;

        permissions = policyName[PolicyPrefix.Length..]
            .Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return permissions.Length > 0;
    }

    public Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (TryParsePolicyName(policyName, out var permissions))
        {
            var policy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(permissions))
                .Build();
            return Task.FromResult<AuthorizationPolicy?>(policy);
        }

        return _fallback.GetPolicyAsync(policyName);
    }

    public Task<AuthorizationPolicy> GetDefaultPolicyAsync() => _fallback.GetDefaultPolicyAsync();

    public Task<AuthorizationPolicy?> GetFallbackPolicyAsync() => _fallback.GetFallbackPolicyAsync();
}
