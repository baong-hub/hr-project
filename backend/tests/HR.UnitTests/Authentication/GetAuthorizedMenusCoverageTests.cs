using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Queries.GetAuthorizedMenus;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Authentication;

/// <summary>
/// Cây menu theo quyền: Super Admin thấy tất cả; user khác thấy menu có quyền (từ user_permissions,
/// hoặc từ quyền của vai trò khi chưa có user_permissions) cùng toàn bộ menu cha của nó.
/// </summary>
public class GetAuthorizedMenusCoverageTests : IDisposable
{
    private const int UserId = 10;
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    // Cây menu mẫu:
    //  1 Dashboard (perm 101)
    //  2 Tuyển dụng
    //     ├─ 3 Tin tuyển dụng (perm 103)
    //     └─ 4 Ứng viên (perm 104)
    //  5 Hệ thống
    //     └─ 6 Người dùng
    //          └─ 7 Phiên đăng nhập (perm 107)
    public GetAuthorizedMenusCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _currentUser.UserId.Returns(UserId);

        _context.Menus.AddRange(
            new Menu { Id = 1, Code = "DASH", Name = "Dashboard", ShortName = "DB", Icon = "home", Route = "/", SortOrder = 1 },
            new Menu { Id = 2, Code = "REC", Name = "Tuyển dụng", SortOrder = 2 },
            new Menu { Id = 3, Code = "REC_JOBS", Name = "Tin tuyển dụng", ParentId = 2, Route = "/jobs", SortOrder = 2 },
            new Menu { Id = 4, Code = "REC_CAND", Name = "Ứng viên", ParentId = 2, Route = "/candidates", SortOrder = 1 },
            new Menu { Id = 5, Code = "SYS", Name = "Hệ thống", SortOrder = 3 },
            new Menu { Id = 6, Code = "SYS_USERS", Name = "Người dùng", ParentId = 5, SortOrder = 1 },
            new Menu { Id = 7, Code = "SYS_SESS", Name = "Phiên đăng nhập", ParentId = 6, SortOrder = 1 });
        _context.Permissions.AddRange(
            new Permission { Id = 101, Code = "dashboard:view", Name = "Xem dashboard", MenuId = 1 },
            new Permission { Id = 103, Code = "jobs:view", Name = "Xem tin", MenuId = 3 },
            new Permission { Id = 104, Code = "candidates:view", Name = "Xem ứng viên", MenuId = 4 },
            new Permission { Id = 107, Code = "sessions:view", Name = "Xem phiên", MenuId = 7 });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private GetAuthorizedMenusQueryHandler Handler() => new(_context, _currentUser);

    private void AddRole(int id, string name, bool isActive = true) =>
        _context.Roles.Add(new Role { Id = id, Name = name, IsActive = isActive, RoleLevelId = 1 });

    private void AddUser(int roleId) =>
        _context.Users.Add(new User { Id = UserId, Username = "u", Email = "u@example.com", PasswordHash = "x", PhoneNumber = "0", RoleId = roleId });

    private static IEnumerable<int> FlattenIds(IEnumerable<MenuDto> menus) =>
        menus.SelectMany(m => new[] { m.Id }.Concat(FlattenIds(m.Children)));

    [Fact]
    public async Task LayMenu_ChuaDangNhap_TraVeRong()
    {
        _currentUser.UserId.Returns(0);

        var result = await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task LayMenu_SuperAdminQuaUserRoles_ThayToanBoCayMenuTheoThuTu()
    {
        AddRole(1, "Super Admin");
        AddUser(1);
        _context.UserRoles.Add(new UserRole { UserId = UserId, RoleId = 1 });
        _context.SaveChanges(); // bản đồng bộ: SaveChangesAsync ép IsActive = true cho bản ghi mới

        var result = (await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None)).ToList();

        result.Select(m => m.Id).Should().Equal(1, 2, 5);
        result[0].Should().BeEquivalentTo(new { Id = 1, Code = "DASH", Name = "Dashboard", ShortName = "DB", Icon = "home", Route = "/", SortOrder = 1 });
        // Con sắp theo SortOrder
        result[1].Children.Select(c => c.Id).Should().Equal(4, 3);
        result[2].Children.Single().Children.Single().Id.Should().Be(7);
        FlattenIds(result).Should().BeEquivalentTo([1, 2, 3, 4, 5, 6, 7]);
    }

    [Fact]
    public async Task LayMenu_SuperAdminQuaVaiTroChinh_KhongCoUserRoles_ThayToanBoMenu()
    {
        AddRole(1, "super_admin");
        AddUser(1);
        _context.SaveChanges(); // bản đồng bộ: SaveChangesAsync ép IsActive = true cho bản ghi mới

        var result = await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None);

        FlattenIds(result).Should().BeEquivalentTo([1, 2, 3, 4, 5, 6, 7]);
    }

    [Fact]
    public async Task LayMenu_VaiTroSuperAdminBiVoHieuHoa_KhongDuocXemTatCa()
    {
        AddRole(1, "Super Admin", isActive: false);
        AddUser(1);
        _context.UserRoles.Add(new UserRole { UserId = UserId, RoleId = 1 });
        _context.UserPermissions.Add(new UserPermission { UserId = UserId, PermissionId = 101 });
        _context.SaveChanges(); // bản đồng bộ: SaveChangesAsync ép IsActive = true cho bản ghi mới

        var result = await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None);

        FlattenIds(result).Should().BeEquivalentTo([1]);
    }

    [Fact]
    public async Task LayMenu_CoQuyenMenuCon_HienMenuConVaToanBoMenuCha_KhongHienMenuAnhEm()
    {
        AddRole(1, "Nhà tuyển dụng");
        AddUser(1);
        _context.UserPermissions.AddRange(
            new UserPermission { UserId = UserId, PermissionId = 103 },
            new UserPermission { UserId = UserId, PermissionId = 107 });
        // Quyền của user khác không được tính
        _context.UserPermissions.Add(new UserPermission { UserId = 99, PermissionId = 101 });
        _context.SaveChanges(); // bản đồng bộ: SaveChangesAsync ép IsActive = true cho bản ghi mới

        var result = (await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None)).ToList();

        result.Select(m => m.Id).Should().Equal(2, 5);
        result[0].Children.Select(c => c.Id).Should().Equal(3);   // không có "Ứng viên" (4)
        result[1].Children.Single().Id.Should().Be(6);              // menu cha trung gian vẫn hiện
        result[1].Children.Single().Children.Single().Id.Should().Be(7);
    }

    // AUTH-UT-122 [BUG-AUTH-06]
    [Theory]
    [InlineData("Super Admin")]
    [InlineData("Nhà tuyển dụng")]
    public async Task LayMenu_MenuBiTat_KhongHienThiKeCaSuperAdmin(string roleName)
    {
        AddRole(1, roleName);
        AddUser(1);
        _context.UserRoles.Add(new UserRole { UserId = UserId, RoleId = 1 });
        _context.UserPermissions.AddRange(
            new UserPermission { UserId = UserId, PermissionId = 101 },
            new UserPermission { UserId = UserId, PermissionId = 103 },
            new UserPermission { UserId = UserId, PermissionId = 107 });
        // Tắt menu lá "Dashboard" (1) và menu cha "Hệ thống" (5): con cháu 6, 7 cũng phải ẩn
        _context.Menus.Find(1)!.IsActive = false;
        _context.Menus.Find(5)!.IsActive = false;
        _context.SaveChanges();

        var result = await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None);

        var ids = FlattenIds(result).ToList();
        ids.Should().NotContain([1, 5, 6, 7]);
        ids.Should().Contain([2, 3]);
    }

    [Fact]
    public async Task LayMenu_HaiMenuConCungCha_ChaChiXuatHienMotLan()
    {
        AddRole(1, "Nhà tuyển dụng");
        AddUser(1);
        _context.UserPermissions.AddRange(
            new UserPermission { UserId = UserId, PermissionId = 103 },
            new UserPermission { UserId = UserId, PermissionId = 104 });
        _context.SaveChanges(); // bản đồng bộ: SaveChangesAsync ép IsActive = true cho bản ghi mới

        var result = (await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None)).ToList();

        result.Should().ContainSingle().Which.Id.Should().Be(2);
        result[0].Children.Select(c => c.Id).Should().Equal(4, 3);
    }

    [Fact]
    public async Task LayMenu_KhongCoUserPermissions_LayQuyenTuCacVaiTroDangKichHoat()
    {
        AddRole(1, "Nhà tuyển dụng");
        AddRole(2, "Kế toán");
        AddRole(3, "Vai trò cũ", isActive: false);
        AddUser(1);
        _context.UserRoles.AddRange(
            new UserRole { UserId = UserId, RoleId = 2 },
            new UserRole { UserId = UserId, RoleId = 3 });
        _context.RolePermissions.AddRange(
            new RolePermission { RoleId = 1, PermissionId = 103 }, // vai trò chính, nhưng user có UserRoles nên không dùng
            new RolePermission { RoleId = 2, PermissionId = 101 },
            new RolePermission { RoleId = 3, PermissionId = 107 }); // vai trò bị vô hiệu hoá
        _context.SaveChanges(); // bản đồng bộ: SaveChangesAsync ép IsActive = true cho bản ghi mới

        var result = await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None);

        FlattenIds(result).Should().BeEquivalentTo([1]);
    }

    [Fact]
    public async Task LayMenu_KhongCoUserPermissionsVaUserRoles_LayQuyenTuVaiTroChinh()
    {
        AddRole(1, "Ứng viên");
        AddRole(2, "Khác");
        AddUser(1);
        _context.RolePermissions.AddRange(
            new RolePermission { RoleId = 1, PermissionId = 104 },
            new RolePermission { RoleId = 2, PermissionId = 101 });
        _context.SaveChanges(); // bản đồng bộ: SaveChangesAsync ép IsActive = true cho bản ghi mới

        var result = await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None);

        FlattenIds(result).Should().BeEquivalentTo([2, 4]);
    }

    // AUTH-UT-121 [BUG-AUTH-05]
    [Fact]
    public async Task LayMenu_VaiTroChinhBiTat_KhongCapMenuCuaVaiTroDo()
    {
        AddRole(1, "Vai trò đã tắt", isActive: false);
        AddUser(1);
        _context.RolePermissions.Add(new RolePermission { RoleId = 1, PermissionId = 104 });
        _context.SaveChanges();

        var result = await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task LayMenu_UserKhongTonTai_TraVeRong()
    {
        // Token còn hạn nhưng user đã không còn trong CSDL
        _context.RolePermissions.Add(new RolePermission { RoleId = 1, PermissionId = 101 });
        _context.SaveChanges(); // bản đồng bộ: SaveChangesAsync ép IsActive = true cho bản ghi mới

        var result = await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task LayMenu_QuyenKhongGanMenuNao_TraVeRong()
    {
        AddRole(1, "Nhà tuyển dụng");
        AddUser(1);
        _context.Permissions.Add(new Permission { Id = 200, Code = "orphan:view", Name = "Không menu", MenuId = 999 });
        _context.UserPermissions.Add(new UserPermission { UserId = UserId, PermissionId = 200 });
        _context.SaveChanges(); // bản đồng bộ: SaveChangesAsync ép IsActive = true cho bản ghi mới

        var result = await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task LayMenu_MenuConTroToiChaKhongTonTai_KhongXuatHienOGoc()
    {
        AddRole(1, "Nhà tuyển dụng");
        AddUser(1);
        _context.Menus.Add(new Menu { Id = 8, Code = "ORPHAN", Name = "Mồ côi", ParentId = 999, SortOrder = 9 });
        _context.Permissions.Add(new Permission { Id = 108, Code = "orphan:menu", Name = "Mồ côi", MenuId = 8 });
        _context.UserPermissions.AddRange(
            new UserPermission { UserId = UserId, PermissionId = 108 },
            new UserPermission { UserId = UserId, PermissionId = 101 });
        _context.SaveChanges(); // bản đồng bộ: SaveChangesAsync ép IsActive = true cho bản ghi mới

        var result = await Handler().Handle(new GetAuthorizedMenusQuery(), CancellationToken.None);

        // Menu có cha không tồn tại không phải menu gốc nên không lọt vào cây
        FlattenIds(result).Should().BeEquivalentTo([1]);
    }
}
