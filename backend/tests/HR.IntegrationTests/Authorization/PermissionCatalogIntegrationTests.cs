using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Infrastructure.Security;
using HR.Infrastructure.Services;
using HR.IntegrationTests.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Authorization;

/// <summary>
/// Mọi mã quyền dùng trong [RequirePermission] phải là quyền có thật trong bảng permissions (do DataSeeder tạo)
/// hoặc là mã hành động được ánh xạ qua <see cref="CurrentUserService.PermissionAliases"/> — tránh gõ sai mã
/// khiến endpoint "vô tình" chỉ còn Admin gọi được.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class PermissionCatalogIntegrationTests(HrApiFactory factory)
{
    private static readonly Assembly ApiAssembly = typeof(Program).Assembly;

    private static string[] PermissionCodesUsedByApi() => ApiAssembly.GetTypes()
        .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
        .SelectMany(t => t.GetCustomAttributes<RequirePermissionAttribute>(true)
            .Concat(t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .SelectMany(m => m.GetCustomAttributes<RequirePermissionAttribute>(true))))
        .SelectMany(a => a.Permissions)
        .Distinct()
        .OrderBy(c => c)
        .ToArray();

    [Fact]
    public async Task RequirePermission_MoiMaQuyen_DeuTonTaiTrongDbHoacCoAlias()
    {
        // Arrange
        var seeded = (await factory.WithDbAsync(db => db.Permissions.Select(p => p.Code).ToListAsync())).ToHashSet();
        var aliases = CurrentUserService.PermissionAliases;

        // Act
        var unknown = PermissionCodesUsedByApi()
            .Where(code => !seeded.Contains(code) && !aliases.ContainsKey(code))
            .ToList();

        // Assert
        unknown.Should().BeEmpty("mã quyền trong [RequirePermission] phải được seed hoặc ánh xạ alias");
    }

    [Fact]
    public async Task PermissionAliases_MoiMaDich_DeuTonTaiTrongDbHoacLaAliasKhac()
    {
        // Arrange
        var seeded = (await factory.WithDbAsync(db => db.Permissions.Select(p => p.Code).ToListAsync())).ToHashSet();
        var aliases = CurrentUserService.PermissionAliases;

        // Act
        var dangling = aliases
            .SelectMany(kv => kv.Value.Select(target => (kv.Key, target)))
            .Where(x => !seeded.Contains(x.target) && !aliases.ContainsKey(x.target))
            .Select(x => $"{x.Key} -> {x.target}")
            .ToList();

        // Assert
        dangling.Should().BeEmpty();
    }

    [Fact]
    public async Task SuperAdmin_DuocCapToanBoQuyen()
    {
        // Act
        var missing = await factory.WithDbAsync(db => db.Permissions
            .Where(p => !db.RolePermissions.Any(rp => rp.PermissionId == p.Id && rp.Role.Name == TestRoles.SuperAdmin))
            .Select(p => p.Code)
            .ToListAsync());

        // Assert
        missing.Should().BeEmpty();
    }
}
