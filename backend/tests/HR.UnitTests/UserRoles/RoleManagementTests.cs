using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.UserRoles;
using HR.Domain.Entities;
using HR.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.UserRoles;

/// <summary>
/// Quản lý vai trò (tạo / sửa / xóa / sao chép), truy vấn vai trò & quyền, và các nhánh chặn còn lại khi gán vai trò.
/// Quy tắc phân cấp: cấp càng nhỏ càng cao; không ai được tạo / sửa / gán vai trò cao hơn cấp của mình.
/// </summary>
public class RoleManagementTests : RbacTestBase
{
    // ───────────── CreateRole ─────────────

    private CreateRoleCommandHandler CreateHandler() => new(Context, CurrentUser);

    [Fact]
    public async Task CreateRole_TrungTen_NemConflict()
    {
        var act = () => CreateHandler().Handle(new CreateRoleCommand("Quản lý", 3, null), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("ROLE_NAME_DUPLICATE");
    }

    [Fact]
    public async Task CreateRole_CapCaoHonNguoiTao_NemForbidden()
    {
        ActAs(userId: 50, minRoleLevel: 2);

        var act = () => CreateHandler().Handle(new CreateRoleCommand("Giám đốc", 1, null), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
        (await Context.Roles.AnyAsync(r => r.Name == "Giám đốc")).Should().BeFalse();
    }

    [Fact]
    public async Task CreateRole_HopLe_TaoVaiTroDangHoatDongVaGhiLog()
    {
        ActAs(userId: 50, minRoleLevel: 2);

        var id = await CreateHandler().Handle(new CreateRoleCommand("Trưởng nhóm", 2, "Quản lý nhóm nhỏ"), CancellationToken.None);

        var role = (await Context.Roles.FindAsync(id))!;
        role.Level.Should().Be(2);
        role.IsActive.Should().BeTrue();
        var log = await Context.RoleChangeLogs.SingleAsync();
        log.RoleId.Should().Be(id);
        log.Action.Should().Be(RoleChangeAction.ROLE_CREATED);
        log.Username.Should().Be("user50@example.com");
    }

    // ───────────── UpdateRole ─────────────

    private UpdateRoleCommandHandler UpdateHandler() => new(Context, CurrentUser, SessionValidation, Realtime);

    [Fact]
    public async Task UpdateRole_KhongTonTai_NemNotFound()
    {
        var act = () => UpdateHandler().Handle(new UpdateRoleCommand(404, "X", 3, null, true), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task UpdateRole_VaiTroSuperAdmin_KhongAiDuocSua()
    {
        var act = () => UpdateHandler().Handle(new UpdateRoleCommand(SuperAdminRoleId, "Admin", 0, null, true), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_SYSTEM_PROTECTED");
    }

    [Fact]
    public async Task UpdateRole_SuaVaiTroCapCaoHonMinh_NemForbidden()
    {
        ActAs(userId: 50, minRoleLevel: 3);

        var act = () => UpdateHandler().Handle(new UpdateRoleCommand(ManagerRoleId, "Quản lý", 3, null, true), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
    }

    [Fact]
    public async Task UpdateRole_NangCapVaiTroCaoHonMinh_NemForbidden()
    {
        ActAs(userId: 50, minRoleLevel: 3);

        var act = () => UpdateHandler().Handle(new UpdateRoleCommand(CandidateRoleId, "Ứng viên", 1, null, true), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Message.Should().Contain("(1)");
        (await Context.Roles.FindAsync(CandidateRoleId))!.Level.Should().Be(5);
    }

    [Fact]
    public async Task UpdateRole_TrungTenVaiTroKhac_NemConflict()
    {
        var act = () => UpdateHandler().Handle(new UpdateRoleCommand(CandidateRoleId, "Quản lý", 5, null, true), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("ROLE_NAME_DUPLICATE");
    }

    [Fact]
    public async Task UpdateRole_ChiDoiTenVaMoTa_GhiLogKhongDongBoQuyen()
    {
        AddUser(100, CandidateRoleId);

        await UpdateHandler().Handle(new UpdateRoleCommand(CandidateRoleId, "Ứng viên tiềm năng", 5, "Mô tả mới", true), CancellationToken.None);

        var role = (await Context.Roles.FindAsync(CandidateRoleId))!;
        role.Name.Should().Be("Ứng viên tiềm năng");
        role.Description.Should().Be("Mô tả mới");
        var log = await Context.RoleChangeLogs.SingleAsync();
        (log.Action, log.OldValue, log.NewValue).Should().Be((RoleChangeAction.ROLE_UPDATED, "Ứng viên", "Ứng viên tiềm năng"));
        await Realtime.DidNotReceiveWithAnyArgs().NotifyPermissionsChangedAsync(default!, default);
    }

    [Fact]
    public async Task UpdateRole_DoiCap_GhiLogVaTangPhienBanQuyenThanhVien()
    {
        AddUser(100, CandidateRoleId);

        await UpdateHandler().Handle(new UpdateRoleCommand(CandidateRoleId, "Ứng viên", 4, null, true), CancellationToken.None);

        (await Context.RoleChangeLogs.SingleAsync()).NewValue.Should().Be("Level 4");
        (await Context.UserSessions.SingleAsync(s => s.UserId == 100)).PermissionsVersion.Should().Be(1);
        await Realtime.Received(1).NotifyPermissionsChangedAsync(
            Arg.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(new[] { 100 })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateRole_KichHoatLaiVaiTro_GhiLogActivatedVaCapLaiQuyen()
    {
        AddUser(100, CandidateRoleId, extraRoleIds: [InactiveRoleId]);

        await UpdateHandler().Handle(new UpdateRoleCommand(InactiveRoleId, "Cộng tác viên", 4, null, true), CancellationToken.None);

        (await Context.RoleChangeLogs.SingleAsync()).Action.Should().Be(RoleChangeAction.ROLE_ACTIVATED);
        Context.UserPermissions.Where(up => up.UserId == 100).Select(up => up.PermissionId)
            .Should().BeEquivalentTo([PermApply, PermReportsView]);
    }

    // ───────────── DeleteRole ─────────────

    private DeleteRoleCommandHandler DeleteHandler() => new(Context, CurrentUser);

    [Fact]
    public async Task DeleteRole_KhongTonTai_NemNotFound()
    {
        await FluentActions.Invoking(() => DeleteHandler().Handle(new DeleteRoleCommand(404), CancellationToken.None))
            .Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task DeleteRole_SuperAdmin_NemForbidden()
    {
        await FluentActions.Invoking(() => DeleteHandler().Handle(new DeleteRoleCommand(SuperAdminRoleId), CancellationToken.None))
            .Should().ThrowAsync<ForbiddenException>();
    }

    [Theory]
    [InlineData(EmployerRoleId)]   // cùng cấp 3
    [InlineData(ManagerRoleId)]    // cấp 2, cao hơn
    public async Task DeleteRole_VaiTroKhongThapHonCapMinh_NemForbidden(int roleId)
    {
        ActAs(userId: 50, minRoleLevel: 3);

        var act = () => DeleteHandler().Handle(new DeleteRoleCommand(roleId), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
    }

    [Fact]
    public async Task DeleteRole_DangCoNhanVien_NemConflict()
    {
        AddUser(100, CandidateRoleId);
        AddUser(101, CandidateRoleId);

        var act = () => DeleteHandler().Handle(new DeleteRoleCommand(CandidateRoleId), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Message.Should().Contain("2 nhân viên");
        (await Context.Roles.FindAsync(CandidateRoleId))!.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteRole_KhongConNhanVien_XoaMemVaGhiLog()
    {
        ActAs(userId: 50, minRoleLevel: 2);

        await DeleteHandler().Handle(new DeleteRoleCommand(CandidateRoleId), CancellationToken.None);

        (await Context.Roles.FindAsync(CandidateRoleId))!.IsActive.Should().BeFalse();
        (await Context.RoleChangeLogs.SingleAsync()).Action.Should().Be(RoleChangeAction.ROLE_DELETED);
    }

    // ───────────── CloneRole ─────────────

    private CloneRoleCommandHandler CloneHandler() => new(Context, CurrentUser);

    [Fact]
    public async Task CloneRole_VaiTroNguonKhongTonTai_NemNotFound()
    {
        var act = () => CloneHandler().Handle(new CloneRoleCommand(404, "Bản sao"), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("SOURCE_ROLE_NOT_FOUND");
    }

    [Fact]
    public async Task CloneRole_NguonCapCaoHonMinh_NemForbidden()
    {
        ActAs(userId: 50, minRoleLevel: 3);

        var act = () => CloneHandler().Handle(new CloneRoleCommand(ManagerRoleId, "Quản lý 2"), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task CloneRole_SaoChepCapVaToanBoQuyenVaGhiLog()
    {
        var id = await CloneHandler().Handle(new CloneRoleCommand(ManagerRoleId, "Quản lý miền Nam"), CancellationToken.None);

        var clone = (await Context.Roles.FindAsync(id))!;
        clone.Level.Should().Be(2);
        clone.Description.Should().StartWith("Clone from Quản lý.");
        Context.RolePermissions.Where(rp => rp.RoleId == id).Select(rp => new { rp.PermissionId, rp.DataScope })
            .Should().BeEquivalentTo(new[]
            {
                new { PermissionId = PermJobsCreate, DataScope = DataScope.ALL },
                new { PermissionId = PermReportsView, DataScope = DataScope.SITE }
            });
        var log = await Context.RoleChangeLogs.SingleAsync();
        (log.Action, log.OldValue, log.NewValue).Should().Be((RoleChangeAction.ROLE_CLONED, "Quản lý", "Quản lý miền Nam"));
    }

    // ───────────── GetRoles / GetRoleById ─────────────

    [Fact]
    public async Task GetRoles_TimKiemTheoTenHoacMoTaVaLocTrangThai()
    {
        var handler = new GetRolesQueryHandler(Context, CurrentUser);

        (await handler.Handle(new GetRolesQuery(Search: "chi nhánh"), CancellationToken.None)).Items
            .Should().ContainSingle().Which.Id.Should().Be(ManagerRoleId);
        (await handler.Handle(new GetRolesQuery(IsActive: false), CancellationToken.None)).Items
            .Should().ContainSingle().Which.Id.Should().Be(InactiveRoleId);
    }

    [Fact]
    public async Task GetRoles_DemNhanVienTheoPhamViSite()
    {
        AddUser(100, CandidateRoleId, HanoiSiteId);
        AddUser(101, CandidateRoleId, HcmSiteId);
        CurrentUser.GetDataScope("user-role:view").Returns(DataScope.SITE);

        var result = await new GetRolesQueryHandler(Context, CurrentUser).Handle(new GetRolesQuery(Search: "Ứng viên"), CancellationToken.None);

        var item = result.Items.Should().ContainSingle().Subject;
        item.UserCount.Should().Be(1, "chỉ đếm nhân viên thuộc chi nhánh Hà Nội");
        item.PermissionCount.Should().Be(1);
    }

    [Fact]
    public async Task GetRoleById_KhongTonTai_TraVeNull()
    {
        (await new GetRoleByIdQueryHandler(Context, CurrentUser).Handle(new GetRoleByIdQuery(404), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task GetRoleById_TraVeCapQuyenVaSoNhanVien()
    {
        AddUser(100, ManagerRoleId, HanoiSiteId);
        AddUser(101, ManagerRoleId, HcmSiteId);

        var dto = await new GetRoleByIdQueryHandler(Context, CurrentUser).Handle(new GetRoleByIdQuery(ManagerRoleId), CancellationToken.None);

        dto!.LevelName.Should().Be("Quản lý");
        dto.IsSystem.Should().BeFalse();
        dto.UserCount.Should().Be(2);
        dto.Permissions.Select(p => p.PermissionCode).Should().BeEquivalentTo("jobs:create", "reports:view");
    }

    [Fact]
    public async Task GetRoleById_SuperAdminLaVaiTroHeThong_DemTheoSite()
    {
        AddUser(100, SuperAdminRoleId, HcmSiteId);
        CurrentUser.GetDataScope("user-role:view").Returns(DataScope.SITE);

        var dto = await new GetRoleByIdQueryHandler(Context, CurrentUser).Handle(new GetRoleByIdQuery(SuperAdminRoleId), CancellationToken.None);

        dto!.IsSystem.Should().BeTrue();
        dto.UserCount.Should().Be(0);
    }

    // ───────────── GetUserRoles / GetUserPermissionSummary ─────────────

    [Fact]
    public async Task GetUserRoles_KhongTonTai_NemNotFound()
    {
        await FluentActions.Invoking(() => new GetUserRolesQueryHandler(Context, CurrentUser).Handle(new GetUserRolesQuery(404), CancellationToken.None))
            .Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task GetUserRoles_PhamViSiteXemNhanVienChiNhanhKhac_NemForbidden()
    {
        AddUser(100, CandidateRoleId, HcmSiteId);
        CurrentUser.GetDataScope("user-role:view").Returns(DataScope.SITE);

        await FluentActions.Invoking(() => new GetUserRolesQueryHandler(Context, CurrentUser).Handle(new GetUserRolesQuery(100), CancellationToken.None))
            .Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task GetUserRoles_TraVeDanhSachVaiTro()
    {
        AddUser(100, EmployerRoleId, extraRoleIds: [CandidateRoleId]);

        var result = await new GetUserRolesQueryHandler(Context, CurrentUser).Handle(new GetUserRolesQuery(100), CancellationToken.None);

        result.Should().BeEquivalentTo([EmployerRoleId, CandidateRoleId]);
    }

    [Fact]
    public async Task GetPermissionSummary_KhongTonTai_NemNotFound()
    {
        await FluentActions.Invoking(() => new GetUserPermissionSummaryQueryHandler(Context, CurrentUser)
                .Handle(new GetUserPermissionSummaryQuery(404), CancellationToken.None))
            .Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task GetPermissionSummary_PhamViSiteChiNhanhKhac_NemForbidden()
    {
        AddUser(100, CandidateRoleId, HcmSiteId);
        CurrentUser.GetDataScope("user-role:view").Returns(DataScope.SITE);

        await FluentActions.Invoking(() => new GetUserPermissionSummaryQueryHandler(Context, CurrentUser)
                .Handle(new GetUserPermissionSummaryQuery(100), CancellationToken.None))
            .Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task GetPermissionSummary_GopQuyenTuCacVaiTroBoQuaVaiTroDaTat()
    {
        AddUser(100, ManagerRoleId, extraRoleIds: [EmployerRoleId, InactiveRoleId]);

        var result = await new GetUserPermissionSummaryQueryHandler(Context, CurrentUser)
            .Handle(new GetUserPermissionSummaryQuery(100), CancellationToken.None);

        var jobs = result.Single(p => p.PermissionCode == "jobs:create");
        jobs.DataScope.Should().Be(DataScope.ALL, "lấy phạm vi rộng nhất giữa Quản lý (ALL) và NTD (SITE)");
        jobs.GrantedByRoles.Should().BeEquivalentTo("Quản lý", "Nhà tuyển dụng");
        // reports:view có ở Quản lý (SITE) và Cộng tác viên (ALL, đã tắt): vai trò đã tắt không được tính
        var reports = result.Single(p => p.PermissionCode == "reports:view");
        reports.DataScope.Should().Be(DataScope.SITE);
        reports.GrantedByRoles.Should().Equal("Quản lý");
    }

    // ───────────── GetRoleChangeLogs / GetRoleLevels ─────────────

    [Fact]
    public async Task GetRoleChangeLogs_ChiLogCuaVaiTroMoiNhatTruoc()
    {
        Context.RoleChangeLogs.AddRange(
            new RoleChangeLog { Id = 1, RoleId = ManagerRoleId, Username = "a", Action = RoleChangeAction.ROLE_CREATED, CreatedAt = DateTime.Now.AddDays(-2) },
            new RoleChangeLog { Id = 2, RoleId = ManagerRoleId, Username = "b", Action = RoleChangeAction.PERMISSION_ASSIGNED, NewValue = "10#ALL", CreatedAt = DateTime.Now },
            new RoleChangeLog { Id = 3, RoleId = EmployerRoleId, Username = "c", Action = RoleChangeAction.ROLE_CREATED, CreatedAt = DateTime.Now });
        await Context.SaveChangesAsync();

        var result = await new GetRoleChangeLogsQueryHandler(Context).Handle(new GetRoleChangeLogsQuery(ManagerRoleId), CancellationToken.None);

        result.Select(l => l.Id).Should().Equal(2, 1);
        result[0].Action.Should().Be("PERMISSION_ASSIGNED");
        result[0].NewValue.Should().Be("10#ALL");
    }

    [Fact]
    public async Task GetRoleLevels_SapXepTheoCap()
    {
        var result = await new GetRoleLevelsQueryHandler(Context).Handle(new GetRoleLevelsQuery(), CancellationToken.None);

        result.Select(l => l.Level).Should().Equal(0, 2, 3, 4, 5);
        result[0].Name.Should().Be("Hệ thống");
    }

    // ───────────── Gán vai trò: các nhánh chặn còn lại ─────────────

    [Fact]
    public async Task AssignUserRoles_PhamViSiteGanChoNhanVienChiNhanhKhac_NemForbidden()
    {
        AddUser(100, CandidateRoleId, HcmSiteId);
        CurrentUser.GetDataScope("user-role:assign").Returns(DataScope.SITE);

        var act = () => new AssignUserRolesCommandHandler(Context, CurrentUser, SessionValidation, Realtime)
            .Handle(new AssignUserRolesCommand(100, [EmployerRoleId]), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task AssignUserRoles_DanhSachRong_NemValidation()
    {
        AddUser(100, CandidateRoleId);

        var act = () => new AssignUserRolesCommandHandler(Context, CurrentUser, SessionValidation, Realtime)
            .Handle(new AssignUserRolesCommand(100, []), CancellationToken.None);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainKey("RoleIds");
    }

    [Fact]
    public async Task AssignUserRoles_NhanVienKhongTonTai_NemNotFound()
    {
        var act = () => new AssignUserRolesCommandHandler(Context, CurrentUser, SessionValidation, Realtime)
            .Handle(new AssignUserRolesCommand(404, [EmployerRoleId]), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task AssignUsersToRole_VaiTroKhongTonTai_NemNotFound()
    {
        var act = () => new AssignUsersToRoleCommandHandler(Context, CurrentUser, SessionValidation, Realtime)
            .Handle(new AssignUsersToRoleCommand(404, [100]), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task AssignUsersToRole_VaiTroCapCaoHonMinh_NemForbidden()
    {
        AddUser(50, EmployerRoleId);
        ActAs(userId: 50, minRoleLevel: 3);

        var act = () => new AssignUsersToRoleCommandHandler(Context, CurrentUser, SessionValidation, Realtime)
            .Handle(new AssignUsersToRoleCommand(SuperAdminRoleId, [50]), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
        (await Context.UserRoles.AnyAsync(ur => ur.RoleId == SuperAdminRoleId)).Should().BeFalse();
    }

    [Fact]
    public async Task AssignUsersToRole_PhamViSite_ChiThayDoiThanhVienChiNhanhMinh()
    {
        AddUser(100, CandidateRoleId, HanoiSiteId, EmployerRoleId);  // Hà Nội, đang là NTD
        AddUser(101, CandidateRoleId, HcmSiteId, EmployerRoleId);    // TP.HCM, đang là NTD
        AddUser(102, CandidateRoleId, HcmSiteId);                    // TP.HCM, chưa là NTD
        CurrentUser.GetDataScope("user-role:assign").Returns(DataScope.SITE);

        // Gửi danh sách rỗng + user 102: chỉ gỡ được người Hà Nội, không thêm được người TP.HCM
        await new AssignUsersToRoleCommandHandler(Context, CurrentUser, SessionValidation, Realtime)
            .Handle(new AssignUsersToRoleCommand(EmployerRoleId, [102]), CancellationToken.None);

        Context.UserRoles.Where(ur => ur.RoleId == EmployerRoleId).Select(ur => ur.UserId).Should().Equal(101);
    }

    [Fact]
    public async Task AssignUsersToRole_KhongThayDoi_KhongDongBoQuyen()
    {
        AddUser(100, EmployerRoleId);

        await new AssignUsersToRoleCommandHandler(Context, CurrentUser, SessionValidation, Realtime)
            .Handle(new AssignUsersToRoleCommand(EmployerRoleId, [100]), CancellationToken.None);

        await Realtime.DidNotReceiveWithAnyArgs().NotifyPermissionsChangedAsync(default!, default);
    }

    [Fact]
    public async Task AssignRolePermissions_GuiLaiDungBoQuyenCu_KhongGhiLogKhongDongBoQuyen()
    {
        AddUser(100, CandidateRoleId);

        await new AssignRolePermissionsCommandHandler(Context, CurrentUser, SessionValidation, Realtime).Handle(
            new AssignRolePermissionsCommand(CandidateRoleId, [new PermissionAssignmentDto(PermApply, DataScope.OWN)]), CancellationToken.None);

        (await Context.RoleChangeLogs.AnyAsync()).Should().BeFalse();
        await Realtime.DidNotReceiveWithAnyArgs().NotifyPermissionsChangedAsync(default!, default);
    }

    [Fact]
    public async Task AssignRolePermissions_VaiTroChuaCoThanhVien_LuuQuyenKhongBaoAi()
    {
        await new AssignRolePermissionsCommandHandler(Context, CurrentUser, SessionValidation, Realtime).Handle(
            new AssignRolePermissionsCommand(EmployerRoleId, [new PermissionAssignmentDto(PermReportsView, DataScope.SITE)]), CancellationToken.None);

        Context.RolePermissions.Where(rp => rp.RoleId == EmployerRoleId).Select(rp => rp.PermissionId).Should().Equal(PermReportsView);
        (await Context.RoleChangeLogs.Select(l => l.Action).ToListAsync())
            .Should().BeEquivalentTo([RoleChangeAction.PERMISSION_ASSIGNED, RoleChangeAction.PERMISSION_REVOKED]);
        await Realtime.DidNotReceiveWithAnyArgs().NotifyPermissionsChangedAsync(default!, default);
    }

    // ───────────── Bổ sung theo test plan 05 (RBAC-UT) ─────────────

    /// <summary>User có vai trò chính <paramref name="roleId"/> nhưng KHÔNG có dòng user_roles nào.</summary>
    private User AddPrimaryOnlyUser(int id, int roleId, int siteId = HanoiSiteId)
    {
        var user = AddUser(id, roleId, siteId);
        Context.UserRoles.RemoveRange(Context.UserRoles.Where(ur => ur.UserId == id).ToList());
        Context.SaveChanges();
        return user;
    }

    // RBAC-UT-004
    [Fact]
    public async Task CreateRole_CungCapVoiNguoiTao_DuocPhep()
    {
        ActAs(userId: 50, minRoleLevel: 2);

        var id = await CreateHandler().Handle(new CreateRoleCommand("Trưởng phòng", 2, null), CancellationToken.None);

        (await Context.Roles.FindAsync(id))!.Level.Should().Be(2);
    }

    // RBAC-UT-005
    [Fact]
    public async Task CreateRole_KhongCoUsername_LogGhiSystem()
    {
        CurrentUser.Username.Returns((string?)null);

        var id = await CreateHandler().Handle(new CreateRoleCommand("Thực tập", 4, null), CancellationToken.None);

        var log = await Context.RoleChangeLogs.SingleAsync(l => l.RoleId == id);
        log.Username.Should().Be("system");
    }

    // RBAC-UT-017
    [Fact]
    public async Task UpdateRole_ThanhVienQuaVaiTroChinh_CungDuocDongBo()
    {
        AddPrimaryOnlyUser(100, EmployerRoleId);

        await UpdateHandler().Handle(new UpdateRoleCommand(EmployerRoleId, "Nhà tuyển dụng", 3, null, false), CancellationToken.None);

        (await Context.UserSessions.AsNoTracking().SingleAsync(s => s.UserId == 100)).PermissionsVersion.Should().Be(1);
        SessionValidation.Received(1).InvalidateSessionCache("session-100");
        await Realtime.Received(1).NotifyPermissionsChangedAsync(
            Arg.Is<IReadOnlyCollection<int>>(ids => ids.Contains(100)), Arg.Any<CancellationToken>());
    }

    // RBAC-UT-024 [BUG-RBAC-05]
    [Fact]
    public async Task DeleteRole_ConNguoiDungNhanLamVaiTroChinh_NemConflict()
    {
        AddPrimaryOnlyUser(100, CandidateRoleId);

        var act = () => DeleteHandler().Handle(new DeleteRoleCommand(CandidateRoleId), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("ROLE_HAS_USERS");
        (await Context.Roles.AsNoTracking().SingleAsync(r => r.Id == CandidateRoleId)).IsActive.Should().BeTrue();
    }

    // RBAC-UT-028
    [Fact]
    public async Task AssignRolePermissions_VaiTroKhongTonTai_NemNotFound()
    {
        var act = () => new AssignRolePermissionsCommandHandler(Context, CurrentUser, SessionValidation, Realtime).Handle(
            new AssignRolePermissionsCommand(404, [new PermissionAssignmentDto(PermApply, DataScope.OWN)]), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("ROLE_NOT_FOUND");
    }

    // RBAC-UT-032
    [Fact]
    public async Task AssignRolePermissions_ChiDoiDataScope_GhiLogVaDongBo()
    {
        AddUser(100, CandidateRoleId);

        await new AssignRolePermissionsCommandHandler(Context, CurrentUser, SessionValidation, Realtime).Handle(
            new AssignRolePermissionsCommand(CandidateRoleId, [new PermissionAssignmentDto(PermApply, DataScope.ALL)]), CancellationToken.None);

        (await Context.RolePermissions.SingleAsync(rp => rp.RoleId == CandidateRoleId)).DataScope.Should().Be(DataScope.ALL);
        var logs = await Context.RoleChangeLogs.ToListAsync();
        logs.Should().Contain(l => l.Action == RoleChangeAction.PERMISSION_ASSIGNED && l.NewValue == $"{PermApply}#ALL");
        logs.Should().Contain(l => l.Action == RoleChangeAction.PERMISSION_REVOKED && l.OldValue == $"{PermApply}#OWN");
        (await Context.UserSessions.AsNoTracking().SingleAsync(s => s.UserId == 100)).PermissionsVersion.Should().Be(1);
        await Realtime.Received(1).NotifyPermissionsChangedAsync(
            Arg.Is<IReadOnlyCollection<int>>(ids => ids.Contains(100)), Arg.Any<CancellationToken>());
    }

    // RBAC-UT-033
    [Fact]
    public async Task AssignRolePermissions_TrungLapTrongRequest_LuuMotDong()
    {
        await new AssignRolePermissionsCommandHandler(Context, CurrentUser, SessionValidation, Realtime).Handle(
            new AssignRolePermissionsCommand(EmployerRoleId,
            [
                new PermissionAssignmentDto(PermReportsView, DataScope.SITE),
                new PermissionAssignmentDto(PermReportsView, DataScope.SITE),
            ]), CancellationToken.None);

        (await Context.RolePermissions.CountAsync(rp => rp.RoleId == EmployerRoleId && rp.PermissionId == PermReportsView)).Should().Be(1);
    }

    // RBAC-UT-037 [BUG-RBAC-03 đã sửa]
    [Fact]
    public async Task CloneRole_TenMoiTrungVaiTroCoSan_NemConflict()
    {
        var before = await Context.Roles.CountAsync();

        var act = () => CloneHandler().Handle(new CloneRoleCommand(EmployerRoleId, "Quản lý"), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("ROLE_NAME_DUPLICATE");
        (await Context.Roles.CountAsync()).Should().Be(before);
        (await Context.RoleChangeLogs.AnyAsync()).Should().BeFalse();
    }

    // RBAC-UT-050
    [Fact]
    public async Task AssignUserRoles_NguoiDichCoVaiTroCapCaoDaTat_DuocPhep()
    {
        Context.Roles.Add(new Role { Id = 6, Name = "Admin cũ", Level = 0, RoleLevelId = 1, IsActive = false });
        Context.SaveChanges();
        AddUser(100, CandidateRoleId, HanoiSiteId, 6);
        ActAs(userId: 50, minRoleLevel: 2);

        await new AssignUserRolesCommandHandler(Context, CurrentUser, SessionValidation, Realtime)
            .Handle(new AssignUserRolesCommand(100, [EmployerRoleId]), CancellationToken.None);

        Context.UserRoles.Where(ur => ur.UserId == 100).Select(ur => ur.RoleId).Should().Equal(EmployerRoleId);
    }

    // RBAC-UT-058
    [Fact]
    public async Task AssignUsersToRole_GoNguoiCapCaoHon_NemForbidden()
    {
        AddUser(100, SuperAdminRoleId, HanoiSiteId, EmployerRoleId);
        ActAs(userId: 50, minRoleLevel: 2);

        var act = () => new AssignUsersToRoleCommandHandler(Context, CurrentUser, SessionValidation, Realtime)
            .Handle(new AssignUsersToRoleCommand(EmployerRoleId, []), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
        (await Context.UserRoles.AsNoTracking().AnyAsync(ur => ur.UserId == 100 && ur.RoleId == EmployerRoleId)).Should().BeTrue();
    }

    // RBAC-UT-059
    [Fact]
    public async Task AssignUsersToRole_UserIdKhongTonTai_BoQua()
    {
        AddUser(100, CandidateRoleId);

        await new AssignUsersToRoleCommandHandler(Context, CurrentUser, SessionValidation, Realtime)
            .Handle(new AssignUsersToRoleCommand(EmployerRoleId, [100, 9999]), CancellationToken.None);

        Context.UserRoles.Where(ur => ur.RoleId == EmployerRoleId).Select(ur => ur.UserId).Should().Equal(100);
    }

    // RBAC-UT-062 [BUG-RBAC-04 đã sửa]
    [Theory]
    [InlineData(0, 0, 1, 20)]
    [InlineData(-1, 5000, 1, 200)]
    [InlineData(-5, -3, 1, 20)]
    public async Task GetRoles_ThamSoPhanTrangKhongHopLe_DuocChuanHoa(int page, int pageSize, int expectedPage, int expectedPageSize)
    {
        var result = await new GetRolesQueryHandler(Context, CurrentUser)
            .Handle(new GetRolesQuery(Page: page, PageSize: pageSize), CancellationToken.None);

        result.Meta.Page.Should().Be(expectedPage);
        result.Meta.PageSize.Should().Be(expectedPageSize);
        result.Meta.Total.Should().Be(5);
        result.Items.Should().HaveCount(5);
    }

    private void SeedMenuTree()
    {
        Context.Menus.AddRange(
            new Menu { Id = 1, Code = "HR", Name = "Tuyển dụng", Icon = "briefcase", SortOrder = 2 },
            new Menu { Id = 2, Code = "SYS", Name = "Hệ thống", Icon = "gear", SortOrder = 1 },
            new Menu { Id = 3, Code = "JOBS", Name = "Tin tuyển dụng", ParentId = 1, SortOrder = 1 });
        Context.Permissions.Find(PermJobsCreate)!.MenuId = 3;
        Context.SaveChanges();
    }

    // RBAC-UT-066
    [Fact]
    public async Task GetPermissionTree_DungCayMenuModuleVaHanhDong()
    {
        SeedMenuTree();

        var tree = await new GetPermissionTreeQueryHandler(Context).Handle(new GetPermissionTreeQuery(), CancellationToken.None);

        tree.Select(n => n.Code).Should().Equal("SYS", "HR");
        tree.Should().OnlyContain(n => n.Level == PermissionLevel.MENU);
        var module = tree[1].Children.Should().ContainSingle().Subject;
        module.Code.Should().Be("JOBS");
        module.Level.Should().Be(PermissionLevel.MODULE);
        var action = module.Children.Should().ContainSingle().Subject;
        action.Id.Should().Be(PermJobsCreate);
        action.Code.Should().Be("jobs:create");
        action.Level.Should().Be(PermissionLevel.ACTION);
        action.Icon.Should().BeNull();
        action.Children.Should().BeEmpty();
    }

    // RBAC-UT-067
    [Fact]
    public async Task GetPermissionTree_QuyenKhongGanMenu_KhongXuatHien()
    {
        SeedMenuTree();

        var tree = await new GetPermissionTreeQueryHandler(Context).Handle(new GetPermissionTreeQuery(), CancellationToken.None);

        static IEnumerable<PermissionTreeNodeDto> Flatten(IEnumerable<PermissionTreeNodeDto> nodes) =>
            nodes.SelectMany(n => Flatten(n.Children).Prepend(n));
        var actions = Flatten(tree).Where(n => n.Level == PermissionLevel.ACTION).Select(n => n.Code).ToList();
        actions.Should().Equal("jobs:create");
        actions.Should().NotContain(["reports:view", "applications:create"]);
    }

    // RBAC-UT-074 [BUG-RBAC-06]
    [Fact]
    public async Task GetPermissionSummary_TinhCaVaiTroChinhVaBoQuaQuyenTat()
    {
        AddPrimaryOnlyUser(100, ManagerRoleId);
        Context.Permissions.Find(PermReportsView)!.IsActive = false;
        Context.SaveChanges();

        var result = await new GetUserPermissionSummaryQueryHandler(Context, CurrentUser)
            .Handle(new GetUserPermissionSummaryQuery(100), CancellationToken.None);

        result.Select(p => p.PermissionCode).Should().Equal("jobs:create");
        result[0].GrantedByRoles.Should().Equal("Quản lý");
    }

    // ───────────── Validators ─────────────

    [Theory]
    [InlineData("", false)]
    [InlineData("A", false)]
    [InlineData("HR", true)]
    public void CreateRoleValidator_DoDaiTen(string name, bool valid)
    {
        new CreateRoleValidator().Validate(new CreateRoleCommand(name, 3, null)).IsValid.Should().Be(valid);
    }

    [Fact]
    public void CreateRoleValidator_TenQua100KyTu_BaoLoi()
    {
        new CreateRoleValidator().Validate(new CreateRoleCommand(new string('a', 101), 3, null)).IsValid.Should().BeFalse();
    }

    [Fact]
    public void UpdateRoleValidator_IdVaTenKhongHopLe_BaoHaiLoi()
    {
        new UpdateRoleValidator().Validate(new UpdateRoleCommand(0, "A", 3, null, true)).Errors.Select(e => e.PropertyName)
            .Should().BeEquivalentTo(nameof(UpdateRoleCommand.Id), nameof(UpdateRoleCommand.Name));
    }

    [Fact]
    public void CloneRoleValidator_NguonVaTenMoiKhongHopLe_BaoHaiLoi()
    {
        new CloneRoleValidator().Validate(new CloneRoleCommand(0, "")).Errors.Select(e => e.PropertyName).Distinct()
            .Should().BeEquivalentTo(nameof(CloneRoleCommand.SourceRoleId), nameof(CloneRoleCommand.NewName));
        new CloneRoleValidator().Validate(new CloneRoleCommand(2, "Bản sao")).IsValid.Should().BeTrue();
    }
}
