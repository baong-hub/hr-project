using System.Security.Claims;
using HR.Application.Common.Interfaces;
using HR.Domain.Enums;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace HR.Infrastructure.Services;

public class CurrentUserService(IHttpContextAccessor httpContextAccessor) : ICurrentUserService
{
    // Mã quyền dùng trong [RequirePermission] (số ít, theo hành động) -> mã quyền được seed cho vai trò (số nhiều, theo module).
    public static IReadOnlyDictionary<string, string[]> PermissionAliases { get; } = new Dictionary<string, string[]>
    {
        ["job:apply"] = ["applications:create"],
        ["applications:view"] = ["job:apply", "job:manage"],
        // Không alias sang applications:view / cvs:view: ứng viên cũng có các quyền đó.
        ["job:manage"] = ["jobs:create", "jobs:update", "applications:update"],
        ["job:post"] = ["jobs:create"],
        ["job:save"] = ["saved-jobs:view"],
        ["cv:manage"] = ["cvs:create", "cvs:update"], // NTD cũng có cvs:view
        ["cv:search"] = ["job:manage"],
        ["interview:view"] = ["interviews:view"],
        ["interview:schedule"] = ["interviews:create", "interviews:update"],
        ["interview:respond"] = ["interviews:view"],
        ["notification:view"] = ["notifications:view"],
        ["company:update"] = ["companies:update"],
        ["report:view"] = ["reports:view"],
    };

    public int UserId 
    {
        get
        {
            var id = httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);
            return int.TryParse(id, out var userId) ? userId : 0;
        }
    }

    public string? ClientIp => httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => httpContextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();

    public string? Username => httpContextAccessor.HttpContext?.User?.FindFirstValue(ClaimTypes.Name);

    public string? SessionId => httpContextAccessor.HttpContext?.User?.FindFirst("sid")?.Value
        ?? httpContextAccessor.HttpContext?.User?.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Jti)?.Value;

    public int SiteId
    {
        get
        {
            var siteIdClaim = httpContextAccessor.HttpContext?.User?.FindFirst("siteId")?.Value;
            var claimSiteId = int.TryParse(siteIdClaim, out var siteId) ? siteId : 0;

            // 1. Header "X-Site-Id" (chọn chi nhánh làm việc) — chỉ chấp nhận site user thực sự được phép,
            //    nếu không thì header bị bỏ qua (tránh giả mạo để vượt kiểm tra phạm vi SITE)
            var headerValue = httpContextAccessor.HttpContext?.Request.Headers["X-Site-Id"].ToString();
            if (int.TryParse(headerValue, out var siteIdFromHeader)
                && (IsSuperAdmin || siteIdFromHeader == claimSiteId || AllowedSites.Contains(siteIdFromHeader)))
            {
                return siteIdFromHeader;
            }

            // 2. Fallback về SiteId chính trong JWT Claim
            return claimSiteId;
        }
    }

    public IEnumerable<int> AllowedSites
    {
        get
        {
            var user = httpContextAccessor.HttpContext?.User;
            var allowedSitesClaim = user?.FindFirst("allowedSites")?.Value;
            var sites = (allowedSitesClaim ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.TryParse(s, out var id) ? id : 0)
                .Where(id => id > 0)
                .ToList();

            // [BUG-RBAC-12] Site chính trong claim "siteId" luôn được phép (SiteId đã coi nó hợp lệ); thiếu nó, người phạm vi SITE
            // có allowedSites rỗng (token cũ / không có dòng user_sites) bị lọc mất toàn bộ dữ liệu site của chính mình.
            if (int.TryParse(user?.FindFirst("siteId")?.Value, out var primarySiteId) && primarySiteId > 0 && !sites.Contains(primarySiteId))
                sites.Add(primarySiteId);

            return sites;
        }
    }

    public int MinRoleLevel
    {
        get
        {
            var levelClaim = httpContextAccessor.HttpContext?.User?.FindFirst("minRoleLevel")?.Value;
            return int.TryParse(levelClaim, out var level) ? level : 5; // Mặc định là Nhân viên (5)
        }
    }

    public int? StaffId
    {
        get
        {
            var staffIdClaim = httpContextAccessor.HttpContext?.User?.FindFirst("staffId")?.Value;
            return int.TryParse(staffIdClaim, out var id) ? id : null;
        }
    }

    public bool IsSuperAdmin => MinRoleLevel == 0;

    public bool IsAdmin
    {
        get
        {
            if (IsSuperAdmin) return true;

            var httpContext = httpContextAccessor.HttpContext;
            if (httpContext?.Items.TryGetValue("__CurrentUserService_IsAdmin", out var cached) == true && cached is bool isAdminCached)
            {
                return isAdminCached;
            }

            var user = httpContext?.User;
            if (user != null)
            {
                if (user.IsInRole("Super Admin") || user.IsInRole("Admin"))
                {
                    if (httpContext != null) httpContext.Items["__CurrentUserService_IsAdmin"] = true;
                    return true;
                }

                var accountType = user.FindFirst("accountType")?.Value;
                if (string.Equals(accountType, "Admin", StringComparison.OrdinalIgnoreCase))
                {
                    if (httpContext != null) httpContext.Items["__CurrentUserService_IsAdmin"] = true;
                    return true;
                }
            }

            bool result = false;
            try
            {
                var dbContext = httpContext?.RequestServices.GetService<IApplicationDbContext>();
                if (dbContext != null && UserId > 0)
                {
                    result = dbContext.Users
                        .AsNoTracking()
                        .Any(u => u.Id == UserId && (u.AccountType == AccountType.Admin || u.UserRoles.Any(ur => ur.Role.IsActive && (ur.Role.Name == "Super Admin" || ur.Role.Name == "Admin" || ur.Role.Level == 0))));
                }
            }
            catch { }

            if (httpContext != null) httpContext.Items["__CurrentUserService_IsAdmin"] = result;
            return result;
        }
    }

    public bool HasPermission(string code)
    {
        if (IsAdmin) return true;

        var codesToCheck = new List<string> { code };
        if (PermissionAliases.TryGetValue(code, out var aliases))
        {
            codesToCheck.AddRange(aliases);
        }

        // 1. Check JWT claims first (Instant in-memory check, 0ms)
        var permissions = httpContextAccessor.HttpContext?.User?.FindAll("permission").Select(c => c.Value) ?? Enumerable.Empty<string>();
        if (permissions.Any(p => codesToCheck.Any(c => p == c || p.StartsWith(c + "#"))))
        {
            return true;
        }

        // 2. Check cached DB permissions in HttpContext (avoid repeated DB calls)
        var httpContext = httpContextAccessor.HttpContext;
        if (httpContext != null)
        {
            if (httpContext.Items.TryGetValue("__CurrentUserService_PermCodes", out var cachedPerms) && cachedPerms is HashSet<string> set)
            {
                return codesToCheck.Any(c => set.Contains(c));
            }
        }

        // 3. Fallback to database if not found in JWT claims (load all user permissions at once for request cache)
        try
        {
            var dbContext = httpContext?.RequestServices.GetService<IApplicationDbContext>();
            if (dbContext != null && UserId > 0)
            {
                var userPermCodes = dbContext.UserPermissions
                    .AsNoTracking()
                    .Where(up => up.UserId == UserId)
                    .Select(up => up.Permission.Code)
                    .ToHashSet();

                if (httpContext != null)
                {
                    httpContext.Items["__CurrentUserService_PermCodes"] = userPermCodes;
                }

                if (codesToCheck.Any(c => userPermCodes.Contains(c)))
                {
                    return true;
                }
            }
        }
        catch { }

        return false;
    }

    public DataScope GetDataScope(string permissionCode)
    {
        if (IsAdmin) return DataScope.ALL;

        try
        {
            var dbContext = httpContextAccessor.HttpContext?.RequestServices.GetService<IApplicationDbContext>();
            if (dbContext != null && UserId > 0)
            {
                var userPermScope = dbContext.UserPermissions
                    .AsNoTracking()
                    .Where(up => up.UserId == UserId && up.Permission.Code == permissionCode)
                    .Select(up => (DataScope?)up.DataScope)
                    .FirstOrDefault();

                if (userPermScope.HasValue)
                {
                    return userPermScope.Value;
                }
            }
        }
        catch { }

        var permissions = httpContextAccessor.HttpContext?.User?.FindAll("permission").Select(c => c.Value) ?? Enumerable.Empty<string>();
        var claim = permissions.FirstOrDefault(p => p.StartsWith(permissionCode + "#"));
        if (claim != null)
        {
            var parts = claim.Split('#');
            if (parts.Length > 1 && Enum.TryParse<DataScope>(parts[1], out var scope))
            {
                return scope;
            }
        }
        return DataScope.OWN; // Default
    }
}

