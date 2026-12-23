using System;
using System.Linq;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace HR.UnitTests.UserRoles;

/// <summary>
/// Dữ liệu RBAC dùng chung cho test module Users / UserRoles.
/// Vai trò (cấp càng nhỏ càng cao): Super Admin (0), Quản lý (2), Nhà tuyển dụng (3), Ứng viên (5), Cộng tác viên (4, đã tắt).
/// Chi nhánh: 1 (Hà Nội), 2 (TP.HCM). Mặc định người thao tác là Super Admin (user 1), phạm vi dữ liệu ALL.
/// </summary>
public abstract class RbacTestBase : IDisposable
{
    protected const int SuperAdminRoleId = 1, ManagerRoleId = 2, EmployerRoleId = 3, CandidateRoleId = 4, InactiveRoleId = 5;
    protected const int PermJobsCreate = 10, PermReportsView = 11, PermApply = 12;
    protected const int HanoiSiteId = 1, HcmSiteId = 2;

    protected readonly ApplicationDbContext Context;
    protected readonly ICurrentUserService CurrentUser = Substitute.For<ICurrentUserService>();
    protected readonly ISessionValidationService SessionValidation = Substitute.For<ISessionValidationService>();
    protected readonly IRealtimeUserNotifier Realtime = Substitute.For<IRealtimeUserNotifier>();

    protected RbacTestBase()
    {
        Context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

        Context.RoleLevels.AddRange(
            new RoleLevel { Id = 1, Level = 0, Name = "Hệ thống" },
            new RoleLevel { Id = 2, Level = 2, Name = "Quản lý" },
            new RoleLevel { Id = 3, Level = 3, Name = "Nhân viên" },
            new RoleLevel { Id = 4, Level = 4, Name = "Cộng tác" },
            new RoleLevel { Id = 5, Level = 5, Name = "Bên ngoài" });
        Context.Roles.AddRange(
            new Role { Id = SuperAdminRoleId, Name = "Super Admin", Level = 0, RoleLevelId = 1, IsActive = true },
            new Role { Id = ManagerRoleId, Name = "Quản lý", Level = 2, RoleLevelId = 2, IsActive = true, Description = "Quản lý chi nhánh" },
            new Role { Id = EmployerRoleId, Name = "Nhà tuyển dụng", Level = 3, RoleLevelId = 3, IsActive = true },
            new Role { Id = CandidateRoleId, Name = "Ứng viên", Level = 5, RoleLevelId = 5, IsActive = true },
            new Role { Id = InactiveRoleId, Name = "Cộng tác viên", Level = 4, RoleLevelId = 4, IsActive = false });
        Context.Permissions.AddRange(
            new Permission { Id = PermJobsCreate, Code = "jobs:create", Name = "Tạo tin", IsActive = true },
            new Permission { Id = PermReportsView, Code = "reports:view", Name = "Báo cáo", IsActive = true },
            new Permission { Id = PermApply, Code = "applications:create", Name = "Ứng tuyển", IsActive = true });
        Context.RolePermissions.AddRange(
            new RolePermission { RoleId = ManagerRoleId, PermissionId = PermJobsCreate, DataScope = DataScope.ALL },
            new RolePermission { RoleId = ManagerRoleId, PermissionId = PermReportsView, DataScope = DataScope.SITE },
            new RolePermission { RoleId = EmployerRoleId, PermissionId = PermJobsCreate, DataScope = DataScope.SITE },
            new RolePermission { RoleId = CandidateRoleId, PermissionId = PermApply, DataScope = DataScope.OWN },
            new RolePermission { RoleId = InactiveRoleId, PermissionId = PermReportsView, DataScope = DataScope.ALL });
        Context.Sites.AddRange(
            new Site { Id = HanoiSiteId, Code = "HN", Name = "Hà Nội" },
            new Site { Id = HcmSiteId, Code = "HCM", Name = "TP.HCM" });
        Context.SaveChanges();

        ActAs(userId: 1, minRoleLevel: 0);
        CurrentUser.GetDataScope(Arg.Any<string>()).Returns(DataScope.ALL);
    }

    public void Dispose()
    {
        Context.Database.EnsureDeleted();
        Context.Dispose();
        GC.SuppressFinalize(this);
    }

    protected void ActAs(int userId, int minRoleLevel, int siteId = HanoiSiteId)
    {
        CurrentUser.UserId.Returns(userId);
        CurrentUser.Username.Returns($"user{userId}@example.com");
        CurrentUser.MinRoleLevel.Returns(minRoleLevel);
        CurrentUser.IsSuperAdmin.Returns(minRoleLevel == 0);
        CurrentUser.SessionId.Returns($"session-{userId}");
        CurrentUser.SiteId.Returns(siteId);
        CurrentUser.AllowedSites.Returns(new[] { siteId });
    }

    /// <summary>Thêm user kèm vai trò, một phiên đăng nhập và một refresh token còn hạn.</summary>
    protected User AddUser(int id, int roleId, int siteId = HanoiSiteId, params int[] extraRoleIds)
    {
        var user = new User
        {
            Id = id, Username = $"u{id}", Email = $"u{id}@example.com", FullName = $"Nhân viên {id}",
            Phone = $"09000000{id % 100:00}", RoleId = roleId, SiteId = siteId, IsActive = true,
            CreatedAt = DateTime.Now.AddMinutes(id)
        };
        Context.Users.Add(user);
        foreach (var r in extraRoleIds.Prepend(roleId).Distinct())
            Context.UserRoles.Add(new UserRole { UserId = id, RoleId = r });
        Context.UserSessions.Add(new UserSession { SessionId = $"session-{id}", UserId = id, RefreshToken = $"rt-{id}", ExpiresAt = DateTime.Now.AddDays(1) });
        Context.RefreshTokens.Add(new RefreshToken { UserId = id, Token = $"rt-{id}", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        Context.SaveChanges();
        return user;
    }
}
