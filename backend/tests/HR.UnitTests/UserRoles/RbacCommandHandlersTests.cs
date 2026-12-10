using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.UserRoles;
using HR.Application.Users;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.UserRoles;

/// <summary>
/// Unit test cho các thao tác thay đổi quyền (RBAC): phân cấp vai trò, audit log, giữ quyền gán riêng,
/// tăng phiên bản quyền (không đăng xuất) khi quyền thay đổi và Least Privilege khi tạo tài khoản.
/// </summary>
public class RbacCommandHandlersTests : IDisposable
{
    private const int SuperAdminRoleId = 1, ManagerRoleId = 2, EmployerRoleId = 3, CandidateRoleId = 4;
    private const int PermJobsCreate = 10, PermReportsView = 11, PermApply = 12;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly ISessionValidationService _sessionValidation = Substitute.For<ISessionValidationService>();
    private readonly IRealtimeUserNotifier _realtime = Substitute.For<IRealtimeUserNotifier>();

    public RbacCommandHandlersTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new ApplicationDbContext(options);

        _context.Roles.AddRange(
            new Role { Id = SuperAdminRoleId, Name = "Super Admin", Level = 0, IsActive = true },
            new Role { Id = ManagerRoleId, Name = "Quản lý", Level = 2, IsActive = true },
            new Role { Id = EmployerRoleId, Name = "Nhà tuyển dụng", Level = 3, IsActive = true },
            new Role { Id = CandidateRoleId, Name = "Ứng viên", Level = 5, IsActive = true });
        _context.Permissions.AddRange(
            new Permission { Id = PermJobsCreate, Code = "jobs:create", Name = "Tạo tin", IsActive = true },
            new Permission { Id = PermReportsView, Code = "reports:view", Name = "Báo cáo", IsActive = true },
            new Permission { Id = PermApply, Code = "applications:create", Name = "Ứng tuyển", IsActive = true });
        _context.RolePermissions.AddRange(
            new RolePermission { RoleId = EmployerRoleId, PermissionId = PermJobsCreate, DataScope = DataScope.SITE },
            new RolePermission { RoleId = CandidateRoleId, PermissionId = PermApply, DataScope = DataScope.OWN });
        _context.SaveChanges();

        // Mặc định: người thao tác là Super Admin (id 1, phiên "admin-session")
        ActAs(userId: 1, minRoleLevel: 0);
        _currentUser.GetDataScope(Arg.Any<string>()).Returns(DataScope.ALL);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void ActAs(int userId, int minRoleLevel)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.Username.Returns($"user{userId}@example.com");
        _currentUser.MinRoleLevel.Returns(minRoleLevel);
        _currentUser.IsSuperAdmin.Returns(minRoleLevel == 0);
        _currentUser.SessionId.Returns($"session-{userId}");
    }

    private User AddUser(int id, int roleId, params int[] extraRoleIds)
    {
        var user = new User { Id = id, Username = $"u{id}", Email = $"u{id}@example.com", RoleId = roleId, SiteId = 1, IsActive = true };
        _context.Users.Add(user);
        foreach (var r in extraRoleIds.Prepend(roleId).Distinct())
            _context.UserRoles.Add(new UserRole { UserId = id, RoleId = r });
        _context.UserSessions.Add(new UserSession { SessionId = $"session-{id}", UserId = id, RefreshToken = $"rt-{id}", ExpiresAt = DateTime.Now.AddDays(1) });
        _context.RefreshTokens.Add(new RefreshToken { UserId = id, Token = $"rt-{id}", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        _context.SaveChanges();
        return user;
    }

    private AssignUserRolesCommandHandler AssignUserRolesHandler() => new(_context, _currentUser, _sessionValidation, _realtime);
    private AssignRolePermissionsCommandHandler AssignRolePermissionsHandler() => new(_context, _currentUser, _sessionValidation, _realtime);
    private AssignUsersToRoleCommandHandler AssignUsersToRoleHandler() => new(_context, _currentUser, _sessionValidation, _realtime);

    // ---------- AssignUserRoles ----------

    [Fact]
    public async Task AssignUserRoles_DoiVaiTro_CapNhatVaiTroChinhVaQuyenKeThua()
    {
        // Arrange
        AddUser(100, CandidateRoleId);

        // Act
        await AssignUserRolesHandler().Handle(new AssignUserRolesCommand(100, [EmployerRoleId]), CancellationToken.None);

        // Assert
        (await _context.Users.FindAsync(100))!.RoleId.Should().Be(EmployerRoleId);
        _context.UserRoles.Where(ur => ur.UserId == 100).Select(ur => ur.RoleId).Should().BeEquivalentTo([EmployerRoleId]);
        _context.UserPermissions.Where(up => up.UserId == 100).Select(up => up.PermissionId).Should().BeEquivalentTo([PermJobsCreate]);
    }

    [Fact]
    public async Task AssignUserRoles_DoiVaiTro_TangPhienBanQuyenGiuPhienVaRefreshToken()
    {
        // Arrange
        AddUser(100, CandidateRoleId);

        // Act
        await AssignUserRolesHandler().Handle(new AssignUserRolesCommand(100, [EmployerRoleId]), CancellationToken.None);

        // Assert
        // Không bắt đăng nhập lại: phiên + refresh token vẫn còn, chỉ access token cũ (pv thấp hơn) phải refresh
        var session = await _context.UserSessions.SingleAsync(s => s.UserId == 100);
        session.IsRevoked.Should().BeFalse();
        session.PermissionsVersion.Should().Be(1);
        (await _context.RefreshTokens.SingleAsync(t => t.UserId == 100)).IsRevoked.Should().BeFalse();
        _sessionValidation.Received(1).InvalidateSessionCache("session-100");
        await _realtime.Received(1).NotifyPermissionsChangedAsync(
            Arg.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(new[] { 100 })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AssignUserRoles_KhongDoiGi_KhongTangPhienBanQuyen()
    {
        // Arrange
        AddUser(100, CandidateRoleId);

        // Act
        await AssignUserRolesHandler().Handle(new AssignUserRolesCommand(100, [CandidateRoleId]), CancellationToken.None);

        // Assert
        (await _context.UserSessions.SingleAsync(s => s.UserId == 100)).PermissionsVersion.Should().Be(0);
        _sessionValidation.DidNotReceive().InvalidateSessionCache(Arg.Any<string>());
        await _realtime.DidNotReceive().NotifyPermissionsChangedAsync(Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AssignUserRoles_DoiVaiTro_GhiAuditLogGanVaThuHoi()
    {
        // Arrange
        AddUser(100, CandidateRoleId);

        // Act
        await AssignUserRolesHandler().Handle(new AssignUserRolesCommand(100, [EmployerRoleId]), CancellationToken.None);

        // Assert
        var logs = await _context.RoleChangeLogs.ToListAsync();
        logs.Should().Contain(l => l.RoleId == EmployerRoleId && l.Action == RoleChangeAction.USER_ASSIGNED && l.UserId == 1 && l.NewValue!.Contains("u100@example.com"));
        logs.Should().Contain(l => l.RoleId == CandidateRoleId && l.Action == RoleChangeAction.USER_REVOKED && l.OldValue!.Contains("u100@example.com"));
    }

    [Fact]
    public async Task AssignUserRoles_GiuNguyenQuyenGanRiengIsCustom()
    {
        // Arrange
        AddUser(100, CandidateRoleId);
        _context.UserPermissions.Add(new UserPermission { UserId = 100, PermissionId = PermReportsView, DataScope = DataScope.OWN, IsCustom = true });
        await _context.SaveChangesAsync();

        // Act
        await AssignUserRolesHandler().Handle(new AssignUserRolesCommand(100, [EmployerRoleId]), CancellationToken.None);

        // Assert
        _context.UserPermissions.Should().Contain(up => up.UserId == 100 && up.PermissionId == PermReportsView && up.IsCustom);
    }

    [Fact]
    public async Task AssignUserRoles_NguoiCapThapDoiVaiTroNguoiCapCao_NemForbidden()
    {
        // Arrange: người thao tác cấp 2 cố đổi vai trò của Super Admin
        AddUser(100, SuperAdminRoleId);
        ActAs(userId: 50, minRoleLevel: 2);

        // Act
        var act = () => AssignUserRolesHandler().Handle(new AssignUserRolesCommand(100, [CandidateRoleId]), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ForbiddenException>();
        _context.UserRoles.Should().Contain(ur => ur.UserId == 100 && ur.RoleId == SuperAdminRoleId);
    }

    [Fact]
    public async Task AssignUserRoles_GanVaiTroCapCaoHonMinh_NemForbidden()
    {
        // Arrange
        AddUser(100, CandidateRoleId);
        ActAs(userId: 50, minRoleLevel: 2);

        // Act
        var act = () => AssignUserRolesHandler().Handle(new AssignUserRolesCommand(100, [SuperAdminRoleId]), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task AssignUserRoles_VaiTroKhongTonTai_NemNotFound()
    {
        // Arrange
        AddUser(100, CandidateRoleId);

        // Act
        var act = () => AssignUserRolesHandler().Handle(new AssignUserRolesCommand(100, [999]), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<NotFoundException>();
    }

    // ---------- AssignRolePermissions ----------

    [Fact]
    public async Task AssignRolePermissions_ThayDoiQuyen_DongBoQuyenVaTangPhienBanQuyenThanhVien()
    {
        // Arrange
        AddUser(100, EmployerRoleId);
        AddUser(101, CandidateRoleId);

        // Act: Nhà tuyển dụng có thêm reports:view, bỏ jobs:create
        await AssignRolePermissionsHandler().Handle(
            new AssignRolePermissionsCommand(EmployerRoleId, [new PermissionAssignmentDto(PermReportsView, DataScope.SITE)]),
            CancellationToken.None);

        // Assert
        _context.UserPermissions.Where(up => up.UserId == 100).Select(up => up.PermissionId).Should().BeEquivalentTo([PermReportsView]);
        (await _context.UserSessions.SingleAsync(s => s.UserId == 100)).PermissionsVersion.Should().Be(1);
        (await _context.UserSessions.SingleAsync(s => s.UserId == 101)).PermissionsVersion.Should().Be(0, "không phải thành viên vai trò");
        var logs = await _context.RoleChangeLogs.Where(l => l.RoleId == EmployerRoleId).ToListAsync();
        logs.Should().Contain(l => l.Action == RoleChangeAction.PERMISSION_ASSIGNED);
        logs.Should().Contain(l => l.Action == RoleChangeAction.PERMISSION_REVOKED);
    }

    [Fact]
    public async Task AssignRolePermissions_NguoiThaoTacTuPhanQuyenChoVaiTroCungCap_NemForbidden()
    {
        // Arrange: người cấp 3 không được tự nâng quyền cho vai trò cấp 3 (của chính mình)
        ActAs(userId: 50, minRoleLevel: 3);

        // Act
        var act = () => AssignRolePermissionsHandler().Handle(
            new AssignRolePermissionsCommand(EmployerRoleId, [new PermissionAssignmentDto(PermReportsView, DataScope.ALL)]),
            CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task AssignRolePermissions_VaiTroSuperAdmin_NemForbidden()
    {
        // Act
        var act = () => AssignRolePermissionsHandler().Handle(new AssignRolePermissionsCommand(SuperAdminRoleId, []), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task AssignRolePermissions_QuyenKhongTonTai_NemNotFound()
    {
        // Act
        var act = () => AssignRolePermissionsHandler().Handle(
            new AssignRolePermissionsCommand(EmployerRoleId, [new PermissionAssignmentDto(999, DataScope.OWN)]),
            CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<NotFoundException>();
    }

    // ---------- AssignUsersToRole ----------

    [Fact]
    public async Task AssignUsersToRole_GoVaiTroCuoiCung_NemConflict()
    {
        // Arrange
        AddUser(100, CandidateRoleId);

        // Act
        var act = () => AssignUsersToRoleHandler().Handle(new AssignUsersToRoleCommand(CandidateRoleId, []), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ConflictException>();
    }

    [Fact]
    public async Task AssignUsersToRole_GoVaiTroChinh_ChuyenVaiTroChinhSangVaiTroConLai()
    {
        // Arrange
        AddUser(100, EmployerRoleId, CandidateRoleId);

        // Act
        await AssignUsersToRoleHandler().Handle(new AssignUsersToRoleCommand(EmployerRoleId, []), CancellationToken.None);

        // Assert
        (await _context.Users.FindAsync(100))!.RoleId.Should().Be(CandidateRoleId);
        _context.UserPermissions.Where(up => up.UserId == 100).Select(up => up.PermissionId).Should().BeEquivalentTo([PermApply]);
        (await _context.UserSessions.SingleAsync(s => s.UserId == 100)).PermissionsVersion.Should().Be(1);
    }

    [Fact]
    public async Task AssignUsersToRole_ThemThanhVien_GhiAuditLog()
    {
        // Arrange
        AddUser(100, CandidateRoleId);

        // Act
        await AssignUsersToRoleHandler().Handle(new AssignUsersToRoleCommand(EmployerRoleId, [100]), CancellationToken.None);

        // Assert
        _context.UserRoles.Should().Contain(ur => ur.UserId == 100 && ur.RoleId == EmployerRoleId);
        _context.RoleChangeLogs.Should().Contain(l => l.RoleId == EmployerRoleId && l.Action == RoleChangeAction.USER_ASSIGNED);
    }

    // ---------- UpdateRole ----------

    [Fact]
    public async Task UpdateRole_VoHieuHoa_XoaQuyenKeThuaVaTangPhienBanQuyenThanhVien()
    {
        // Arrange
        AddUser(100, CandidateRoleId, EmployerRoleId);
        await AssignUserRolesHandler().Handle(new AssignUserRolesCommand(100, [CandidateRoleId, EmployerRoleId, ManagerRoleId]), CancellationToken.None);
        _context.UserSessions.Add(new UserSession { SessionId = "session-100b", UserId = 100, ExpiresAt = DateTime.Now.AddDays(1) });
        await _context.SaveChangesAsync();
        var handler = new UpdateRoleCommandHandler(_context, _currentUser, _sessionValidation, _realtime);

        // Act
        await handler.Handle(new UpdateRoleCommand(EmployerRoleId, "Nhà tuyển dụng", 3, null, IsActive: false), CancellationToken.None);

        // Assert
        _context.UserPermissions.Where(up => up.UserId == 100).Select(up => up.PermissionId).Should().NotContain(PermJobsCreate);
        var otherDevice = await _context.UserSessions.SingleAsync(s => s.SessionId == "session-100b");
        otherDevice.IsRevoked.Should().BeFalse("máy khác vẫn đăng nhập, chỉ cần refresh token");
        otherDevice.PermissionsVersion.Should().BeGreaterThan(0);
        _context.RoleChangeLogs.Should().Contain(l => l.RoleId == EmployerRoleId && l.Action == RoleChangeAction.ROLE_DEACTIVATED);
    }

    // ---------- CreateUser (Least Privilege) ----------

    [Fact]
    public async Task CreateUser_KhongChonVaiTro_NhanVaiTroItQuyenNhat()
    {
        // Arrange
        var hasher = Substitute.For<IPasswordHasher>();
        hasher.Hash(Arg.Any<string>()).Returns("hash");
        var handler = new CreateUserCommandHandler(_context, hasher, _currentUser);

        // Act
        var id = await handler.Handle(NewCreateUser(roleIds: null, AccountType.User), CancellationToken.None);

        // Assert
        var user = await _context.Users.FindAsync(id);
        user!.RoleId.Should().Be(CandidateRoleId);
        _context.UserRoles.Should().Contain(ur => ur.UserId == id && ur.RoleId == CandidateRoleId);
    }

    [Fact]
    public async Task CreateUser_KhongPhaiSuperAdminTaoTaiKhoanAdmin_NemForbidden()
    {
        // Arrange
        ActAs(userId: 50, minRoleLevel: 2);
        var handler = new CreateUserCommandHandler(_context, Substitute.For<IPasswordHasher>(), _currentUser);

        // Act
        var act = () => handler.Handle(NewCreateUser([CandidateRoleId], AccountType.Admin), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ForbiddenException>();
        _context.Users.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateUser_KhongPhaiSuperAdminGanVaiTroCapCao_NemForbidden()
    {
        // Arrange
        ActAs(userId: 50, minRoleLevel: 2);
        var handler = new CreateUserCommandHandler(_context, Substitute.For<IPasswordHasher>(), _currentUser);

        // Act
        var act = () => handler.Handle(NewCreateUser([SuperAdminRoleId], AccountType.User), CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ForbiddenException>();
    }

    private static CreateUserCommand NewCreateUser(List<int>? roleIds, AccountType accountType) => new(
        Username: "new.user",
        Password: "Password123",
        FullName: "Người dùng mới",
        Email: "new.user@example.com",
        Phone: null,
        Address: null,
        AccountType: accountType,
        SiteId: 1,
        AccessibleSiteIds: [],
        RoleIds: roleIds);
}
