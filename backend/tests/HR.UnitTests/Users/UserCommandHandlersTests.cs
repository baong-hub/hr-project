using System;
using System.Collections.Generic;
using System.IO;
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
using HR.UnitTests.UserRoles;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using SkiaSharp;
using Xunit;

namespace HR.UnitTests.Users;

/// <summary>
/// Quản lý tài khoản: tạo / sửa / khóa / đặt lại mật khẩu / ảnh đại diện / cấp quyền trực tiếp.
/// Trọng tâm: chống leo thang đặc quyền, Least Privilege, thu hồi phiên khi khóa hoặc đổi mật khẩu, audit log.
/// </summary>
public class UserCommandHandlersTests : RbacTestBase
{
    private readonly IPasswordHasher _passwordHasher = Substitute.For<IPasswordHasher>();

    public UserCommandHandlersTests()
    {
        _passwordHasher.Hash(Arg.Any<string>()).Returns(ci => $"hashed:{ci.Arg<string>()}");
    }

    // ───────────── CreateUser ─────────────

    private CreateUserCommandHandler CreateHandler() => new(Context, _passwordHasher, CurrentUser);

    private static CreateUserCommand NewUser(List<int>? roleIds = null, List<int>? siteIds = null,
        string username = "newuser", string? email = "new@example.com", AccountType type = AccountType.User) =>
        new(username, "Secret@123", "Nguyễn Văn Mới", email, "0911222333", "Hà Nội", type, HanoiSiteId, siteIds ?? [], roleIds);

    [Fact]
    public async Task Create_TrungTenDangNhap_NemConflict()
    {
        AddUser(100, CandidateRoleId);

        var act = () => CreateHandler().Handle(NewUser(username: "u100"), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("USER_EXISTS");
    }

    [Fact]
    public async Task Create_TrungEmail_NemConflict()
    {
        AddUser(100, CandidateRoleId);

        var act = () => CreateHandler().Handle(NewUser(email: "u100@example.com"), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("EMAIL_EXISTS");
    }

    [Fact]
    public async Task Create_VaiTroKhongTonTai_NemNotFoundVaKhongTaoTaiKhoan()
    {
        var act = () => CreateHandler().Handle(NewUser([EmployerRoleId, 404]), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Message.Should().Contain("404");
        (await Context.Users.AnyAsync(u => u.Username == "newuser")).Should().BeFalse();
    }

    [Fact]
    public async Task Create_ChuaCauHinhVaiTroNaoDangHoatDong_NemConflict()
    {
        await Context.Roles.ForEachAsync(r => r.IsActive = false);
        await Context.SaveChangesAsync();

        var act = () => CreateHandler().Handle(NewUser(), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("ROLE_NOT_CONFIGURED");
    }

    [Fact]
    public async Task Create_NhieuVaiTro_LuuMatKhauBamVaiTroChinhCaoNhatVaHopQuyen()
    {
        var id = await CreateHandler().Handle(NewUser([CandidateRoleId, EmployerRoleId, ManagerRoleId], [HanoiSiteId, HcmSiteId]), CancellationToken.None);

        var user = await Context.Users.SingleAsync(u => u.Id == id);
        user.PasswordHash.Should().Be("hashed:Secret@123");
        user.RoleId.Should().Be(ManagerRoleId, "vai trò chính là vai trò có cấp cao nhất");
        user.IsActive.Should().BeTrue();
        Context.UserRoles.Where(ur => ur.UserId == id).Select(ur => ur.RoleId)
            .Should().BeEquivalentTo([CandidateRoleId, EmployerRoleId, ManagerRoleId]);
        Context.UserSites.Where(us => us.UserId == id).Select(us => us.SiteId).Should().BeEquivalentTo([HanoiSiteId, HcmSiteId]);

        // jobs:create có ở Quản lý (ALL) và NTD (SITE): lấy phạm vi rộng nhất (giá trị enum nhỏ nhất)
        var permissions = await Context.UserPermissions.Where(up => up.UserId == id).ToListAsync();
        permissions.Select(p => p.PermissionId).Should().BeEquivalentTo([PermJobsCreate, PermReportsView, PermApply]);
        permissions.Single(p => p.PermissionId == PermJobsCreate).DataScope.Should().Be(DataScope.ALL);
    }

    [Fact]
    public async Task Create_KhongChonChiNhanh_MacDinhDuocVaoChiNhanhChinh()
    {
        var id = await CreateHandler().Handle(NewUser([CandidateRoleId]), CancellationToken.None);

        Context.UserSites.Where(us => us.UserId == id).Select(us => us.SiteId).Should().Equal(HanoiSiteId);
    }

    [Fact]
    public async Task Create_VaiTroDaTat_KhongCapQuyenCuaVaiTroDo()
    {
        var id = await CreateHandler().Handle(NewUser([InactiveRoleId]), CancellationToken.None);

        (await Context.UserPermissions.AnyAsync(up => up.UserId == id)).Should().BeFalse();
    }

    [Fact]
    public async Task Create_SuperAdminTaoTaiKhoanAdmin_DuocPhep()
    {
        var id = await CreateHandler().Handle(NewUser([ManagerRoleId], type: AccountType.Admin), CancellationToken.None);

        (await Context.Users.FindAsync(id))!.AccountType.Should().Be(AccountType.Admin);
    }

    // ───────────── UpdateUser ─────────────

    private UpdateUserCommandHandler UpdateHandler() => new(Context, CurrentUser, SessionValidation, Realtime);

    private static UpdateUserCommand EditUser(int id, List<int>? roleIds = null, bool isActive = true,
        string? email = null, AccountType type = AccountType.User, List<int>? siteIds = null) =>
        new(id, "Tên mới", email ?? $"u{id}@example.com", "0988777666", "Đà Nẵng", type, HcmSiteId, siteIds ?? [], isActive, roleIds);

    [Fact]
    public async Task Update_TaiKhoanKhongTonTai_NemNotFound()
    {
        var act = () => UpdateHandler().Handle(EditUser(404), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Update_KhongPhaiSuperAdminDoiLoaiTaiKhoan_NemForbidden()
    {
        AddUser(100, CandidateRoleId);
        ActAs(userId: 50, minRoleLevel: 2);

        var act = () => UpdateHandler().Handle(EditUser(100, type: AccountType.Admin), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ACCOUNT_TYPE_FORBIDDEN");
    }

    [Fact]
    public async Task Update_KhongPhaiSuperAdminSuaNguoiCapCaoHon_NemForbidden()
    {
        AddUser(100, ManagerRoleId);
        ActAs(userId: 50, minRoleLevel: 3);

        var act = () => UpdateHandler().Handle(EditUser(100), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
        (await Context.Users.FindAsync(100))!.FullName.Should().Be("Nhân viên 100");
    }

    [Fact]
    public async Task Update_KhongPhaiSuperAdminGanVaiTroCapCaoHon_NemForbidden()
    {
        AddUser(100, CandidateRoleId);
        ActAs(userId: 50, minRoleLevel: 3);

        var act = () => UpdateHandler().Handle(EditUser(100, [ManagerRoleId]), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Message.Should().Contain("Quản lý");
    }

    [Fact]
    public async Task Update_EmailDaThuocNguoiKhac_NemConflict()
    {
        AddUser(100, CandidateRoleId);
        AddUser(101, CandidateRoleId);

        var act = () => UpdateHandler().Handle(EditUser(100, email: "u101@example.com"), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("EMAIL_EXISTS");
    }

    [Fact]
    public async Task Update_ThongTinCoBan_CapNhatVaThayChiNhanh()
    {
        AddUser(100, CandidateRoleId);
        Context.UserSites.Add(new UserSite { UserId = 100, SiteId = HanoiSiteId });
        await Context.SaveChangesAsync();
        ActAs(userId: 50, minRoleLevel: 2);

        await UpdateHandler().Handle(EditUser(100, siteIds: [HcmSiteId]), CancellationToken.None);

        var user = (await Context.Users.FindAsync(100))!;
        user.FullName.Should().Be("Tên mới");
        user.Phone.Should().Be("0988777666");
        user.Address.Should().Be("Đà Nẵng");
        user.SiteId.Should().Be(HcmSiteId);
        Context.UserSites.Where(us => us.UserId == 100).Select(us => us.SiteId).Should().Equal(HcmSiteId);
        await Realtime.DidNotReceiveWithAnyArgs().NotifyPermissionsChangedAsync(default!, default);
    }

    [Fact]
    public async Task Update_KhongGuiChiNhanh_MacDinhChiNhanhChinh()
    {
        AddUser(100, CandidateRoleId);

        await UpdateHandler().Handle(EditUser(100), CancellationToken.None);

        Context.UserSites.Where(us => us.UserId == 100).Select(us => us.SiteId).Should().Equal(HcmSiteId);
    }

    [Fact]
    public async Task Update_KhoaTaiKhoan_ThuHoiMoiPhienDangNhap()
    {
        AddUser(100, CandidateRoleId);

        await UpdateHandler().Handle(EditUser(100, isActive: false), CancellationToken.None);

        (await Context.Users.FindAsync(100))!.IsActive.Should().BeFalse();
        var session = await Context.UserSessions.SingleAsync(s => s.UserId == 100);
        session.IsRevoked.Should().BeTrue();
        session.RevokedBy.Should().Be(1);
        (await Context.RefreshTokens.SingleAsync(t => t.UserId == 100)).IsRevoked.Should().BeTrue();
        SessionValidation.Received().InvalidateSessionCache("session-100");
    }

    [Fact]
    public async Task Update_DoiVaiTro_DoiVaiTroChinhGhiAuditLogVaDongBoQuyen()
    {
        AddUser(100, CandidateRoleId);

        await UpdateHandler().Handle(EditUser(100, [EmployerRoleId]), CancellationToken.None);

        (await Context.Users.FindAsync(100))!.RoleId.Should().Be(EmployerRoleId);
        Context.UserRoles.Where(ur => ur.UserId == 100).Select(ur => ur.RoleId).Should().Equal(EmployerRoleId);
        var logs = await Context.RoleChangeLogs.ToListAsync();
        logs.Should().ContainSingle(l => l.RoleId == EmployerRoleId && l.Action == RoleChangeAction.USER_ASSIGNED && l.NewValue!.Contains("User #100"));
        logs.Should().ContainSingle(l => l.RoleId == CandidateRoleId && l.Action == RoleChangeAction.USER_REVOKED);
        Context.UserPermissions.Where(up => up.UserId == 100).Select(up => up.PermissionId).Should().Equal(PermJobsCreate);
        await Realtime.Received(1).NotifyPermissionsChangedAsync(
            Arg.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(new[] { 100 })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Update_GuiLaiDungVaiTroCu_KhongGhiLogKhongDongBoQuyen()
    {
        AddUser(100, CandidateRoleId);

        await UpdateHandler().Handle(EditUser(100, [CandidateRoleId]), CancellationToken.None);

        (await Context.RoleChangeLogs.AnyAsync()).Should().BeFalse();
        await Realtime.DidNotReceiveWithAnyArgs().NotifyPermissionsChangedAsync(default!, default);
    }

    [Fact]
    public async Task Update_VaiTroMoiKhongTonTai_NemNotFound()
    {
        AddUser(100, CandidateRoleId);

        var act = () => UpdateHandler().Handle(EditUser(100, [404]), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("ROLE_NOT_FOUND");
    }

    // ───────────── DeleteUser / ResetPassword ─────────────

    [Fact]
    public async Task Delete_TaiKhoanKhongTonTai_NemNotFound()
    {
        var act = () => new DeleteUserCommandHandler(Context, CurrentUser, SessionValidation).Handle(new DeleteUserCommand(404), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Delete_XoaMem_KhoaTaiKhoanVaThuHoiPhien()
    {
        AddUser(100, CandidateRoleId);

        await new DeleteUserCommandHandler(Context, CurrentUser, SessionValidation).Handle(new DeleteUserCommand(100), CancellationToken.None);

        var user = await Context.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == 100);
        user.IsActive.Should().BeFalse();
        (await Context.UserSessions.SingleAsync(s => s.UserId == 100)).IsRevoked.Should().BeTrue();
        (await Context.RefreshTokens.SingleAsync(t => t.UserId == 100)).IsRevoked.Should().BeTrue();
    }

    [Fact]
    public async Task Delete_NguoiCapThapXoaNguoiCapCao_NemForbidden()
    {
        AddUser(100, SuperAdminRoleId);
        ActAs(userId: 50, minRoleLevel: 2);

        var act = () => new DeleteUserCommandHandler(Context, CurrentUser, SessionValidation).Handle(new DeleteUserCommand(100), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
        (await Context.Users.FindAsync(100))!.IsActive.Should().BeTrue();
        (await Context.UserSessions.SingleAsync(s => s.UserId == 100)).IsRevoked.Should().BeFalse();
    }

    [Fact]
    public async Task ResetPassword_TaiKhoanKhongTonTai_NemNotFound()
    {
        var act = () => new ResetPasswordCommandHandler(Context, _passwordHasher, CurrentUser, SessionValidation)
            .Handle(new ResetPasswordCommand(404, "NewPass@123"), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task ResetPassword_DoiMatKhauBamVaBuocDangNhapLai()
    {
        AddUser(100, CandidateRoleId);

        await new ResetPasswordCommandHandler(Context, _passwordHasher, CurrentUser, SessionValidation)
            .Handle(new ResetPasswordCommand(100, "NewPass@123"), CancellationToken.None);

        (await Context.Users.FindAsync(100))!.PasswordHash.Should().Be("hashed:NewPass@123");
        (await Context.UserSessions.SingleAsync(s => s.UserId == 100)).IsRevoked.Should().BeTrue();
        (await Context.RefreshTokens.SingleAsync(t => t.UserId == 100)).IsRevoked.Should().BeTrue();
    }

    [Fact]
    public async Task ResetPassword_NguoiCapThapDatLaiMatKhauNguoiCapCao_NemForbidden()
    {
        AddUser(100, SuperAdminRoleId);
        var originalHash = (await Context.Users.FindAsync(100))!.PasswordHash;
        ActAs(userId: 50, minRoleLevel: 2);

        var act = () => new ResetPasswordCommandHandler(Context, _passwordHasher, CurrentUser, SessionValidation)
            .Handle(new ResetPasswordCommand(100, "NewPass@123"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
        (await Context.Users.FindAsync(100))!.PasswordHash.Should().Be(originalHash);
        (await Context.UserSessions.SingleAsync(s => s.UserId == 100)).IsRevoked.Should().BeFalse();
    }

    // ───────────── UploadUserAvatar ─────────────

    private static MemoryStream PngImage(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100);
        return new MemoryStream(data.ToArray());
    }

    private (UploadUserAvatarCommandHandler Handler, string WebRoot) AvatarHandler()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "hr-avatar-tests", Guid.NewGuid().ToString("N"));
        var env = Substitute.For<IWebHostEnvironmentAccessor>();
        env.WebRootPath.Returns(webRoot);
        return (new UploadUserAvatarCommandHandler(Context, env, CurrentUser), webRoot);
    }

    [Fact]
    public async Task UploadAvatar_NguoiCapThapDoiAnhNguoiCapCao_NemForbidden()
    {
        AddUser(100, SuperAdminRoleId);
        ActAs(userId: 50, minRoleLevel: 2);
        var (handler, webRoot) = AvatarHandler();
        try
        {
            var act = () => handler.Handle(new UploadUserAvatarCommand(100, PngImage(10, 10), "a.png"), CancellationToken.None);

            (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("ROLE_LEVEL_INVALID");
            Directory.Exists(webRoot).Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(webRoot)) Directory.Delete(webRoot, true);
        }
    }

    [Fact]
    public async Task UploadAvatar_TaiKhoanKhongTonTai_NemNotFound()
    {
        var (handler, _) = AvatarHandler();

        var act = () => handler.Handle(new UploadUserAvatarCommand(404, PngImage(10, 10), "a.png"), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task UploadAvatar_FileKhongPhaiAnh_NemInvalidImage()
    {
        AddUser(100, CandidateRoleId);
        var (handler, webRoot) = AvatarHandler();
        try
        {
            var fake = new MemoryStream("<?php echo 'hack'; ?>"u8.ToArray());

            var act = () => handler.Handle(new UploadUserAvatarCommand(100, fake, "avatar.png"), CancellationToken.None);

            (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_IMAGE");
            (await Context.Users.FindAsync(100))!.AvatarUrl.Should().BeNull();
        }
        finally
        {
            if (Directory.Exists(webRoot)) Directory.Delete(webRoot, true);
        }
    }

    [Fact]
    public async Task UploadAvatar_AnhHopLe_CatVuong300LuuPngVaCapNhatUrl()
    {
        AddUser(100, CandidateRoleId);
        var (handler, webRoot) = AvatarHandler();
        try
        {
            // Đuôi .exe do client gửi bị bỏ qua: luôn lưu thành .png
            var url = await handler.Handle(new UploadUserAvatarCommand(100, PngImage(800, 400), "avatar.exe"), CancellationToken.None);

            url.Should().MatchRegex(@"^/uploads/avatars/100/avatar_\d{14}\.png$");
            (await Context.Users.FindAsync(100))!.AvatarUrl.Should().Be(url);

            var filePath = Path.Combine(webRoot, url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            using var saved = SKBitmap.Decode(filePath);
            saved.Width.Should().Be(300);
            saved.Height.Should().Be(300);
        }
        finally
        {
            if (Directory.Exists(webRoot)) Directory.Delete(webRoot, true);
        }
    }

    // ───────────── AssignUserDirectPermissions ─────────────

    private AssignUserDirectPermissionsCommandHandler DirectPermissionsHandler() => new(Context, CurrentUser);

    [Fact]
    public async Task DirectPermissions_KhongPhaiSuperAdmin_NemForbidden()
    {
        AddUser(100, CandidateRoleId);
        ActAs(userId: 50, minRoleLevel: 2);

        var act = () => DirectPermissionsHandler().Handle(
            new AssignUserDirectPermissionsCommand(50, [new PermissionAssignmentDto(PermReportsView, DataScope.ALL)]), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("PERMISSION_ASSIGN_FORBIDDEN");
        (await Context.UserPermissions.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task DirectPermissions_TaiKhoanKhongTonTai_NemNotFound()
    {
        var act = () => DirectPermissionsHandler().Handle(new AssignUserDirectPermissionsCommand(404, []), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task DirectPermissions_ThayToanBoQuyenCuBangQuyenGanRieng()
    {
        AddUser(100, CandidateRoleId);
        Context.UserPermissions.Add(new UserPermission { UserId = 100, PermissionId = PermApply, DataScope = DataScope.OWN });
        await Context.SaveChangesAsync();

        await DirectPermissionsHandler().Handle(new AssignUserDirectPermissionsCommand(100,
        [
            new PermissionAssignmentDto(PermReportsView, DataScope.SITE),
            new PermissionAssignmentDto(PermJobsCreate, DataScope.OWN)
        ]), CancellationToken.None);

        var permissions = await Context.UserPermissions.Where(up => up.UserId == 100).ToListAsync();
        permissions.Select(p => (p.PermissionId, p.DataScope)).Should().BeEquivalentTo(
            [(PermReportsView, DataScope.SITE), (PermJobsCreate, DataScope.OWN)]);
        permissions.Should().OnlyContain(p => p.IsCustom);
    }

    // ───────────── Bổ sung các ca còn thiếu (USER-UT-008 … 047) ─────────────

    // USER-UT-008
    [Fact]
    public async Task Create_NhieuChiNhanh_TaoDuUserSite()
    {
        var id = await CreateHandler().Handle(NewUser([CandidateRoleId], [1, 2, 3]), CancellationToken.None);

        Context.UserSites.Where(us => us.UserId == id).Select(us => us.SiteId).Should().BeEquivalentTo([1, 2, 3]);
    }

    // USER-UT-013
    [Fact]
    public async Task Create_GanVaiTroCungCapVoiMinh_DuocPhep()
    {
        ActAs(userId: 50, minRoleLevel: 2);

        var id = await CreateHandler().Handle(NewUser([ManagerRoleId]), CancellationToken.None);

        (await Context.Users.FindAsync(id))!.RoleId.Should().Be(ManagerRoleId);
    }

    // USER-UT-014
    [Fact]
    public async Task Create_EmailNull_LuuChuoiRong()
    {
        // Có sẵn 1 tài khoản email rỗng: email null không được kiểm tra trùng
        var existing = AddUser(100, CandidateRoleId);
        existing.Email = string.Empty;
        await Context.SaveChangesAsync();

        var id = await CreateHandler().Handle(NewUser([CandidateRoleId], email: null), CancellationToken.None);

        (await Context.Users.FindAsync(id))!.Email.Should().BeEmpty();
    }

    // USER-UT-020
    [Fact]
    public async Task Update_GiuNguyenEmailCuaChinhMinh_KhongBaoTrung()
    {
        AddUser(100, CandidateRoleId);

        await UpdateHandler().Handle(EditUser(100, email: "u100@example.com"), CancellationToken.None);

        (await Context.Users.FindAsync(100))!.Email.Should().Be("u100@example.com");
    }

    // USER-UT-024
    [Fact]
    public async Task Update_EmailNull_GiuEmailCu()
    {
        AddUser(100, CandidateRoleId);

        await UpdateHandler().Handle(EditUser(100) with { Email = null }, CancellationToken.None);

        (await Context.Users.FindAsync(100))!.Email.Should().Be("u100@example.com");
    }

    // USER-UT-026
    [Fact]
    public async Task Update_MoKhoaTaiKhoan_KhongThuHoiPhien()
    {
        var user = AddUser(100, CandidateRoleId);
        user.IsActive = false;
        await Context.SaveChangesAsync();

        await UpdateHandler().Handle(EditUser(100, isActive: true), CancellationToken.None);

        (await Context.Users.FindAsync(100))!.IsActive.Should().BeTrue();
        (await Context.UserSessions.SingleAsync(s => s.UserId == 100)).IsRevoked.Should().BeFalse();
        (await Context.RefreshTokens.SingleAsync(t => t.UserId == 100)).IsRevoked.Should().BeFalse();
        SessionValidation.DidNotReceiveWithAnyArgs().InvalidateSessionCache(default!);
    }

    // USER-UT-029
    [Fact]
    public async Task Update_KhongGuiVaiTro_GiuNguyenVaiTro()
    {
        AddUser(100, EmployerRoleId, HanoiSiteId, CandidateRoleId);

        await UpdateHandler().Handle(EditUser(100, roleIds: null), CancellationToken.None);

        Context.UserRoles.Where(ur => ur.UserId == 100).Select(ur => ur.RoleId).Should().BeEquivalentTo([EmployerRoleId, CandidateRoleId]);
        (await Context.Users.FindAsync(100))!.RoleId.Should().Be(EmployerRoleId);
        (await Context.RoleChangeLogs.AnyAsync()).Should().BeFalse();
        await Realtime.DidNotReceiveWithAnyArgs().NotifyPermissionsChangedAsync(default!, default);
    }

    // USER-UT-030
    [Fact]
    public async Task Update_SuperAdminDoiLoaiTaiKhoanVaSuaNguoiCapCao_DuocPhep()
    {
        AddUser(100, SuperAdminRoleId);

        await UpdateHandler().Handle(EditUser(100, type: AccountType.Admin), CancellationToken.None);

        var user = (await Context.Users.FindAsync(100))!;
        user.AccountType.Should().Be(AccountType.Admin);
        user.FullName.Should().Be("Tên mới");
    }

    // USER-UT-034 [BUG-USER-06]
    [Fact]
    public async Task Delete_TuXoaChinhMinh_NemBadRequest()
    {
        AddUser(100, ManagerRoleId);
        ActAs(userId: 100, minRoleLevel: 2);

        var act = () => new DeleteUserCommandHandler(Context, CurrentUser, SessionValidation).Handle(new DeleteUserCommand(100), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("CANNOT_DELETE_SELF");
        (await Context.Users.FindAsync(100))!.IsActive.Should().BeTrue();
    }

    // USER-UT-042 [BUG-USER-07]
    [Fact]
    public async Task UploadAvatar_DoiAnhLanHai_XoaAnhCu()
    {
        var user = AddUser(100, CandidateRoleId);
        var (handler, webRoot) = AvatarHandler();
        try
        {
            const string oldUrl = "/uploads/avatars/100/avatar_20000101000000.png";
            var oldPath = Path.Combine(webRoot, oldUrl.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(oldPath)!);
            await File.WriteAllBytesAsync(oldPath, PngImage(10, 10).ToArray());
            user.AvatarUrl = oldUrl;
            await Context.SaveChangesAsync();

            var url = await handler.Handle(new UploadUserAvatarCommand(100, PngImage(50, 50), "a.png"), CancellationToken.None);

            File.Exists(oldPath).Should().BeFalse("ảnh cũ phải bị xoá để không để lại rác / dữ liệu cá nhân");
            Directory.GetFiles(Path.GetDirectoryName(oldPath)!).Select(Path.GetFileName)
                .Should().ContainSingle().Which.Should().Be(Path.GetFileName(url));
        }
        finally
        {
            if (Directory.Exists(webRoot)) Directory.Delete(webRoot, true);
        }
    }

    // USER-UT-046
    [Fact]
    public async Task DirectPermissions_DanhSachRong_XoaHetQuyenGanRieng()
    {
        AddUser(100, CandidateRoleId);
        Context.UserPermissions.AddRange(
            new UserPermission { UserId = 100, PermissionId = PermApply, DataScope = DataScope.OWN },
            new UserPermission { UserId = 100, PermissionId = PermReportsView, DataScope = DataScope.ALL, IsCustom = true });
        await Context.SaveChangesAsync();

        await DirectPermissionsHandler().Handle(new AssignUserDirectPermissionsCommand(100, []), CancellationToken.None);

        (await Context.UserPermissions.AnyAsync(up => up.UserId == 100)).Should().BeFalse();
    }

    // USER-UT-047 [BUG-USER-08]
    [Fact]
    public async Task DirectPermissions_QuyenKhongTonTai_NemNotFound()
    {
        AddUser(100, CandidateRoleId);
        Context.UserPermissions.Add(new UserPermission { UserId = 100, PermissionId = PermApply, DataScope = DataScope.OWN });
        await Context.SaveChangesAsync();

        var act = () => DirectPermissionsHandler().Handle(new AssignUserDirectPermissionsCommand(100,
            [new PermissionAssignmentDto(9999, DataScope.ALL)]), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("PERMISSION_NOT_FOUND");
        Context.UserPermissions.Where(up => up.UserId == 100).Select(up => up.PermissionId).Should().Equal(PermApply);
    }
}
