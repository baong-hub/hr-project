using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Helpers;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.UnitTests.Security;

public class RolePermissionHelperTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly User _user;

    public RolePermissionHelperTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        _context.Roles.AddRange(
            new Role { Id = 1, Name = "Ứng viên", Level = 5, IsActive = true },
            new Role { Id = 2, Name = "Báo cáo", Level = 3, IsActive = true },
            new Role { Id = 3, Name = "Quản lý (đã tắt)", Level = 1, IsActive = false });
        _context.Permissions.AddRange(
            new Permission { Id = 10, Code = "applications:create", IsActive = true },
            new Permission { Id = 11, Code = "reports:view", IsActive = true },
            new Permission { Id = 12, Code = "user:delete", IsActive = true },
            new Permission { Id = 13, Code = "legacy:disabled", IsActive = false });
        _context.RolePermissions.AddRange(
            new RolePermission { RoleId = 1, PermissionId = 10, DataScope = DataScope.OWN },
            new RolePermission { RoleId = 2, PermissionId = 11, DataScope = DataScope.OWN },
            new RolePermission { RoleId = 2, PermissionId = 13, DataScope = DataScope.OWN },
            new RolePermission { RoleId = 3, PermissionId = 12, DataScope = DataScope.ALL });

        _user = new User { Id = 100, Username = "u", Email = "u@example.com", RoleId = 1 };
        _context.Users.Add(_user);
        _context.UserRoles.AddRange(
            new UserRole { UserId = 100, RoleId = 1 },
            new UserRole { UserId = 100, RoleId = 2 },
            new UserRole { UserId = 100, RoleId = 3 });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    [Fact]
    public async Task GetEffectivePermissionCodesAsync_NhieuVaiTro_HopQuyenCuaVaiTroDangKichHoat()
    {
        // Act
        var codes = await _context.GetEffectivePermissionCodesAsync(_user, CancellationToken.None);

        // Assert: có quyền của vai trò chính + vai trò phụ, không có quyền của vai trò đã tắt / quyền đã tắt
        codes.Should().BeEquivalentTo(["applications:create", "reports:view"]);
    }

    [Fact]
    public async Task GetMinRoleLevelAsync_BoQuaVaiTroDaVoHieuHoa()
    {
        // Act
        var level = await _context.GetMinRoleLevelAsync(_user, CancellationToken.None);

        // Assert: vai trò cấp 1 đã tắt không còn nâng cấp của user
        level.Should().Be(3);
    }

    [Fact]
    public async Task GetMinRoleLevelAsync_KhongConVaiTroNaoKichHoat_TraVeCapThapNhat()
    {
        // Arrange
        foreach (var role in _context.Roles) role.IsActive = false;
        await _context.SaveChangesAsync();

        // Act
        var level = await _context.GetMinRoleLevelAsync(_user, CancellationToken.None);

        // Assert
        level.Should().Be(RoleLevelHelper.LowestLevel);
    }

    [Fact]
    public async Task GetActiveRoleNamesAsync_VaiTroChinhDungDau()
    {
        // Act
        var names = await _context.GetActiveRoleNamesAsync(_user, CancellationToken.None);

        // Assert
        names.Should().Equal("Ứng viên", "Báo cáo");
    }

    // RBAC-UT-087
    [Fact]
    public async Task RebuildUserPermissionsAsync_GiuQuyenRiengVaGopPhamViRongNhat()
    {
        // Arrange: vai trò 4 và 5 cùng cấp quyền 10 (OWN, SITE); quyền kế thừa cũ (11, OWN);
        // quyền riêng (12, ALL) trùng khoá với quyền 12 phạm vi ALL mà vai trò 5 cấp
        _context.Roles.AddRange(
            new Role { Id = 4, Name = "Nhóm A", Level = 4, IsActive = true },
            new Role { Id = 5, Name = "Nhóm B", Level = 4, IsActive = true });
        _context.RolePermissions.AddRange(
            new RolePermission { RoleId = 4, PermissionId = 10, DataScope = DataScope.OWN },
            new RolePermission { RoleId = 5, PermissionId = 10, DataScope = DataScope.SITE },
            new RolePermission { RoleId = 5, PermissionId = 12, DataScope = DataScope.ALL });
        _context.UserPermissions.AddRange(
            new UserPermission { UserId = 100, PermissionId = 11, DataScope = DataScope.OWN, IsCustom = false },
            new UserPermission { UserId = 100, PermissionId = 12, DataScope = DataScope.ALL, IsCustom = true });
        await _context.SaveChangesAsync();

        // Act
        await _context.RebuildUserPermissionsAsync(100, [4, 5], CancellationToken.None);

        // Assert: helper không gọi SaveChanges — DB vẫn như cũ, thay đổi còn chờ lưu
        _context.ChangeTracker.HasChanges().Should().BeTrue();
        (await _context.UserPermissions.AsNoTracking().CountAsync(up => up.PermissionId == 11)).Should().Be(1);

        await _context.SaveChangesAsync();
        var rows = await _context.UserPermissions.AsNoTracking().Where(up => up.UserId == 100)
            .OrderBy(up => up.PermissionId).ToListAsync();
        rows.Select(r => (r.PermissionId, r.DataScope, r.IsCustom)).Should().Equal(
            (10, DataScope.SITE, false),   // gộp OWN + SITE -> phạm vi rộng nhất
            (12, DataScope.ALL, true));    // quyền riêng giữ nguyên, không thêm dòng kế thừa trùng; (11, OWN) cũ bị xoá
    }
}
