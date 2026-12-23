using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.UnitTests.Security;

/// <summary>UserPermissionsHelper (Infrastructure): đồng bộ user_permissions kế thừa từ vai trò, giữ quyền riêng (IsCustom).</summary>
public class UserPermissionsHelperTests : IDisposable
{
    private const int RoleA = 1, RoleB = 2, RoleOff = 3;
    private const int P1 = 10, P2 = 11, P3 = 12;

    private readonly ApplicationDbContext _db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public UserPermissionsHelperTests()
    {
        _db.Roles.AddRange(
            new Role { Id = RoleA, Name = "A", Level = 3, IsActive = true },
            new Role { Id = RoleB, Name = "B", Level = 4, IsActive = true },
            new Role { Id = RoleOff, Name = "Tắt", Level = 2, IsActive = false });
        _db.Permissions.AddRange(
            new Permission { Id = P1, Code = "p1" },
            new Permission { Id = P2, Code = "p2" },
            new Permission { Id = P3, Code = "p3" });
        _db.RolePermissions.AddRange(
            new RolePermission { RoleId = RoleA, PermissionId = P1, DataScope = DataScope.OWN },
            new RolePermission { RoleId = RoleB, PermissionId = P1, DataScope = DataScope.SITE },
            new RolePermission { RoleId = RoleB, PermissionId = P2, DataScope = DataScope.ALL },
            new RolePermission { RoleId = RoleOff, PermissionId = P3, DataScope = DataScope.ALL });
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Database.EnsureDeleted();
        _db.Dispose();
    }

    private void AddUser(int id, params int[] roleIds)
    {
        _db.Users.Add(new User { Id = id, Username = $"u{id}", Email = $"u{id}@x.com", RoleId = roleIds[0] });
        foreach (var r in roleIds) _db.UserRoles.Add(new UserRole { UserId = id, RoleId = r });
        _db.SaveChanges();
    }

    private (int PermissionId, DataScope Scope, bool IsCustom)[] Rows(int userId) =>
        _db.UserPermissions.AsNoTracking().Where(up => up.UserId == userId)
            .OrderBy(up => up.PermissionId).ThenBy(up => up.DataScope)
            .Select(up => new { up.PermissionId, up.DataScope, up.IsCustom }).AsEnumerable()
            .Select(x => (x.PermissionId, x.DataScope, x.IsCustom)).ToArray();

    // RBAC-UT-119
    [Fact]
    public async Task SyncUserPermissions_KhongCoVaiTroDangBat_KhongThayDoi()
    {
        AddUser(100, RoleOff);
        _db.UserPermissions.Add(new UserPermission { UserId = 100, PermissionId = P2, DataScope = DataScope.OWN, IsCustom = false });
        _db.SaveChanges();

        await UserPermissionsHelper.SyncUserPermissionsAsync(_db, 100);

        Rows(100).Should().Equal((P2, DataScope.OWN, false));
    }

    // RBAC-UT-120
    [Fact]
    public async Task SyncUserPermissions_DungLaiQuyenKeThuaGiuQuyenRieng()
    {
        AddUser(100, RoleA, RoleB, RoleOff);
        _db.UserPermissions.AddRange(
            new UserPermission { UserId = 100, PermissionId = P3, DataScope = DataScope.OWN, IsCustom = false }, // kế thừa cũ
            new UserPermission { UserId = 100, PermissionId = P2, DataScope = DataScope.ALL, IsCustom = true });  // riêng, trùng khoá
        _db.SaveChanges();

        await UserPermissionsHelper.SyncUserPermissionsAsync(_db, 100);

        Rows(100).Should().Equal(
            (P1, DataScope.SITE, false),  // OWN + SITE -> rộng nhất
            (P2, DataScope.ALL, true));   // quyền riêng giữ, không tạo trùng; P3 (vai trò tắt / kế thừa cũ) bị bỏ
    }

    // RBAC-UT-121
    [Fact]
    public async Task SyncRoleUsersPermissions_DongBoMoiThanhVienCuaVaiTro()
    {
        AddUser(100, RoleB);
        AddUser(101, RoleB);
        AddUser(102, RoleA, RoleB);
        AddUser(103, RoleA);

        await UserPermissionsHelper.SyncRoleUsersPermissionsAsync(_db, RoleB);

        Rows(100).Should().Equal((P1, DataScope.SITE, false), (P2, DataScope.ALL, false));
        Rows(101).Should().Equal((P1, DataScope.SITE, false), (P2, DataScope.ALL, false));
        Rows(102).Should().Equal((P1, DataScope.SITE, false), (P2, DataScope.ALL, false));
        Rows(103).Should().BeEmpty("không phải thành viên của vai trò B");
    }

    // RBAC-UT-122
    [Fact]
    public async Task SyncAllUsersPermissions_XoaKeThuaCuVaDungLaiChoMoiUser()
    {
        AddUser(100, RoleA);
        AddUser(101, RoleB, RoleOff);
        AddUser(102, RoleOff);
        _db.UserPermissions.AddRange(
            new UserPermission { UserId = 102, PermissionId = P3, DataScope = DataScope.ALL, IsCustom = false }, // kế thừa cũ
            new UserPermission { UserId = 101, PermissionId = P2, DataScope = DataScope.ALL, IsCustom = true },
            new UserPermission { UserId = 100, PermissionId = P3, DataScope = DataScope.SITE, IsCustom = true });
        _db.SaveChanges();

        await UserPermissionsHelper.SyncAllUsersPermissionsAsync(_db);

        Rows(100).Should().Equal((P1, DataScope.OWN, false), (P3, DataScope.SITE, true));
        Rows(101).Should().Equal((P1, DataScope.SITE, false), (P2, DataScope.ALL, true));
        Rows(102).Should().BeEmpty("chỉ có vai trò đã tắt, kế thừa cũ bị xoá");
    }
}
