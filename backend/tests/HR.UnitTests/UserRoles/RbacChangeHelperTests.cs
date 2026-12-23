using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.UserRoles;
using HR.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.UserRoles;

/// <summary>
/// RbacChangeHelper (internal trong HR.Application, không có InternalsVisibleTo) — gọi qua reflection
/// để kiểm tra trực tiếp từng bước dùng chung: phân cấp, thành viên vai trò, đồng bộ quyền + thu hồi cache phiên.
/// </summary>
public class RbacChangeHelperTests : RbacTestBase
{
    private static readonly Type HelperType =
        typeof(CreateRoleCommandHandler).Assembly.GetType("HR.Application.UserRoles.RbacChangeHelper", throwOnError: true)!;

    private static async Task<T> InvokeAsync<T>(string method, params object[] args)
    {
        var task = (Task)HelperType.GetMethod(method, BindingFlags.Public | BindingFlags.Static)!.Invoke(null, args)!;
        await task;
        return task is Task<T> typed ? typed.Result : default!;
    }

    private Task EnsureCanManageAsync(User target) =>
        InvokeAsync<object>("EnsureCanManageUserAsync", Context, CurrentUser, target, CancellationToken.None);

    // RBAC-UT-077
    [Fact]
    public async Task EnsureCanManageUser_SuperAdmin_LuonDuocPhep()
    {
        var target = AddUser(100, SuperAdminRoleId);
        ActAs(userId: 1, minRoleLevel: 0);

        await FluentActions.Awaiting(() => EnsureCanManageAsync(target)).Should().NotThrowAsync();
    }

    // RBAC-UT-078
    [Fact]
    public async Task EnsureCanManageUser_DichCungCap_DuocPhep()
    {
        var target = AddUser(100, ManagerRoleId);
        ActAs(userId: 50, minRoleLevel: 2);

        await FluentActions.Awaiting(() => EnsureCanManageAsync(target)).Should().NotThrowAsync();

        // Đối chứng: đích cấp 0 (cao hơn) thì bị chặn
        var higher = AddUser(101, SuperAdminRoleId);
        (await FluentActions.Awaiting(() => EnsureCanManageAsync(higher)).Should().ThrowAsync<ForbiddenException>())
            .Which.Code.Should().Be("ROLE_LEVEL_INVALID");
    }

    // RBAC-UT-079
    [Fact]
    public async Task EnsureCanManageUser_DichKhongConVaiTroDangBat_DuocPhep()
    {
        Context.Roles.Add(new Role { Id = 6, Name = "Giám đốc (đã tắt)", Level = 0, RoleLevelId = 1, IsActive = false });
        Context.SaveChanges();
        var target = AddUser(100, InactiveRoleId, HanoiSiteId, 6);
        ActAs(userId: 50, minRoleLevel: 3);

        await FluentActions.Awaiting(() => EnsureCanManageAsync(target)).Should().NotThrowAsync();
    }

    // RBAC-UT-080
    [Fact]
    public async Task GetRoleMemberIds_GopUserRolesVaVaiTroChinhKhongTrung()
    {
        AddUser(100, CandidateRoleId, HanoiSiteId, EmployerRoleId);  // A: chỉ qua user_roles
        AddUser(101, EmployerRoleId);                                 // C: cả vai trò chính lẫn user_roles
        AddUser(102, EmployerRoleId);                                 // B: chỉ vai trò chính
        Context.UserRoles.Remove(Context.UserRoles.Single(ur => ur.UserId == 102));
        Context.SaveChanges();

        var ids = await InvokeAsync<List<int>>("GetRoleMemberIdsAsync", Context, EmployerRoleId, CancellationToken.None);

        ids.Should().BeEquivalentTo([100, 101, 102]);
        ids.Should().OnlyHaveUniqueItems();
    }

    private Task ApplyAsync(IReadOnlyCollection<int> userIds) =>
        InvokeAsync<object>("ApplyPermissionChangeAsync", Context, SessionValidation, Realtime, userIds, CancellationToken.None);

    // RBAC-UT-081
    [Fact]
    public async Task ApplyPermissionChange_DanhSachRong_ChiLuuKhongBaoAi()
    {
        Context.Roles.Find(CandidateRoleId)!.Description = "đang sửa";

        await ApplyAsync(Array.Empty<int>());

        Context.ChangeTracker.HasChanges().Should().BeFalse("SaveChanges đã được gọi");
        (await Context.Roles.AsNoTracking().SingleAsync(r => r.Id == CandidateRoleId)).Description.Should().Be("đang sửa");
        SessionValidation.DidNotReceiveWithAnyArgs().InvalidateSessionCache(default!);
        await Realtime.DidNotReceiveWithAnyArgs().NotifyPermissionsChangedAsync(default!, default);
    }

    // RBAC-UT-082
    [Fact]
    public async Task ApplyPermissionChange_XoaCacheSauKhiLuu()
    {
        AddUser(100, CandidateRoleId);
        AddUser(101, EmployerRoleId);
        Context.UserSessions.Add(new UserSession { SessionId = "session-100b", UserId = 100, ExpiresAt = DateTime.Now.AddDays(1) });
        Context.SaveChanges();

        var invalidated = new List<string>();
        SessionValidation.When(s => s.InvalidateSessionCache(Arg.Any<string>())).Do(ci =>
        {
            // Phải chạy SAU SaveChangesAsync: không còn thay đổi chờ lưu, phiên bản quyền đã nằm trong DB
            Context.ChangeTracker.HasChanges().Should().BeFalse();
            var sid = ci.Arg<string>();
            Context.UserSessions.AsNoTracking().Single(s => s.SessionId == sid).PermissionsVersion.Should().Be(1);
            invalidated.Add(sid);
        });
        var userIds = new List<int> { 100, 101 };

        await ApplyAsync(userIds);

        invalidated.Should().BeEquivalentTo(["session-100", "session-100b", "session-101"]);
        await Realtime.Received(1).NotifyPermissionsChangedAsync(
            Arg.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(userIds)), Arg.Any<CancellationToken>());
        Context.UserPermissions.Where(up => up.UserId == 101).Select(up => up.PermissionId).Should().Equal(PermJobsCreate);
    }
}
