using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Profile;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Profile;

/// <summary>Hồ sơ cá nhân: xem hồ sơ của chính mình và đổi mật khẩu.</summary>
public class ProfileCoverageTests : IDisposable
{
    private const int UserId = 5;
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly IPasswordHasher _passwordHasher = Substitute.For<IPasswordHasher>();
    private readonly ISessionValidationService _sessionValidation = Substitute.For<ISessionValidationService>();

    public ProfileCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _currentUser.UserId.Returns(UserId);
        _currentUser.SessionId.Returns("current");
        _passwordHasher.Verify("OldPass1!", "OLD_HASH").Returns(true);
        _passwordHasher.Hash(Arg.Any<string>()).Returns(ci => "HASH:" + ci.Arg<string>());

        _context.Sites.Add(new Site { Id = 1, Code = "HN", Name = "Chi nhánh Hà Nội" });
        _context.Sites.Add(new Site { Id = 2, Code = "BLANK", Name = "  " });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private User AddUser(int id = UserId, Action<User>? configure = null)
    {
        var user = new User
        {
            Id = id,
            Username = "nv" + id,
            Email = $"nv{id}@example.com",
            PasswordHash = "OLD_HASH",
            PhoneNumber = "0911111111",
            FullName = "Phạm Văn D",
            SiteId = 1,
            RoleId = 1
        };
        configure?.Invoke(user);
        _context.Users.Add(user);
        _context.SaveChanges();
        return user;
    }

    // ================= GetMyProfile =================

    private GetMyProfileQueryHandler ProfileHandler() => new(_context, _currentUser);

    [Fact]
    public async Task XemHoSo_ChuaDangNhap_NemForbidden()
    {
        _currentUser.UserId.Returns(0);

        var act = () => ProfileHandler().Handle(new GetMyProfileQuery(), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task XemHoSo_UserKhongTonTai_NemNotFound()
    {
        AddUser(id: 77);

        var act = () => ProfileHandler().Handle(new GetMyProfileQuery(), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("USER_NOT_FOUND");
    }

    [Fact]
    public async Task XemHoSo_TaiKhoanBiKhoa_NemNotFound()
    {
        AddUser(configure: u => u.IsActive = false);

        var act = () => ProfileHandler().Handle(new GetMyProfileQuery(), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task XemHoSo_DayDuThongTin_TraVeDungDuLieuCuaChinhMinh()
    {
        _context.Roles.AddRange(
            new Role { Id = 1, Name = "Nhà tuyển dụng", RoleLevelId = 1 },
            new Role { Id = 2, Name = "Kiểm duyệt", RoleLevelId = 1 });
        AddUser(id: 6, configure: u => u.FullName = "Người khác");
        AddUser(configure: u => { u.AvatarUrl = "me.png"; u.Phone = "0222"; });
        _context.UserRoles.AddRange(
            new UserRole { UserId = UserId, RoleId = 1 },
            new UserRole { UserId = UserId, RoleId = 2 },
            new UserRole { UserId = 6, RoleId = 1 });
        await _context.SaveChangesAsync();

        var dto = await ProfileHandler().Handle(new GetMyProfileQuery(), CancellationToken.None);

        dto.Id.Should().Be(UserId);
        dto.Username.Should().Be("nv5");
        dto.StaffCode.Should().Be("nv5");
        dto.FullName.Should().Be("Phạm Văn D");
        dto.DepartmentName.Should().Be("Chi nhánh Hà Nội");
        dto.PositionNames.Should().BeEquivalentTo(["Nhà tuyển dụng", "Kiểm duyệt"]);
        dto.Email.Should().Be("nv5@example.com");
        dto.Phone.Should().Be("0911111111"); // PhoneNumber ưu tiên hơn Phone
        dto.AvatarUrl.Should().Be("me.png");
    }

    [Fact]
    public async Task XemHoSo_ThieuThongTin_DungGiaTriMacDinh()
    {
        AddUser(configure: u =>
        {
            u.SiteId = 2;          // site tên rỗng
            u.FullName = " ";
            u.Email = "";
            u.PhoneNumber = "";
            u.Phone = null;
        });

        var dto = await ProfileHandler().Handle(new GetMyProfileQuery(), CancellationToken.None);

        dto.DepartmentName.Should().Be("Trụ sở chính");
        dto.FullName.Should().Be("nv5");
        dto.Email.Should().Be("nv5@hr.local");
        dto.Phone.Should().Be("Chưa cập nhật");
        dto.PositionNames.Should().Equal("Nhân viên");
        dto.AvatarUrl.Should().BeNull();
    }

    [Fact]
    public async Task XemHoSo_UngVien_LayTenVaAnhTuHoSoUngVien()
    {
        AddUser(configure: u => { u.FullName = null; u.PhoneNumber = " "; u.Phone = "0333"; });
        _context.Candidates.Add(new Candidate { Id = UserId, FullName = "Ứng Viên E", AvatarUrl = "cand.png" });
        await _context.SaveChangesAsync();

        var dto = await ProfileHandler().Handle(new GetMyProfileQuery(), CancellationToken.None);

        dto.FullName.Should().Be("Ứng Viên E");
        dto.AvatarUrl.Should().Be("cand.png");
        dto.Phone.Should().Be("0333");
    }

    [Fact]
    public async Task XemHoSo_NhaTuyenDung_LayTenPhongBanTenVaLogoTuCongTy()
    {
        AddUser(configure: u => { u.FullName = null; u.SiteId = 2; });
        _context.Companies.Add(new Company { Id = 9, Code = "C9", Name = "Công ty G", LogoUrl = "logo.png" });
        _context.Employers.Add(new Employer { Id = 1, UserId = UserId, CompanyId = 9 });
        await _context.SaveChangesAsync();

        var dto = await ProfileHandler().Handle(new GetMyProfileQuery(), CancellationToken.None);

        dto.DepartmentName.Should().Be("Công ty G");
        dto.FullName.Should().Be("Công ty G");
        dto.AvatarUrl.Should().Be("logo.png");
    }

    [Fact]
    public async Task XemHoSo_NhaTuyenDungChuaGanCongTy_DungTenMacDinh()
    {
        AddUser(configure: u => { u.FullName = null; u.SiteId = 2; });
        _context.Employers.Add(new Employer { Id = 1, UserId = UserId, CompanyId = null });
        await _context.SaveChangesAsync();

        var dto = await ProfileHandler().Handle(new GetMyProfileQuery(), CancellationToken.None);

        dto.DepartmentName.Should().Be("Trụ sở chính");
        dto.FullName.Should().Be("nv5");
        dto.AvatarUrl.Should().BeNull();
    }

    // ================= ChangePassword =================

    private ChangePasswordCommandHandler ChangeHandler() => new(_context, _currentUser, _passwordHasher, _sessionValidation);

    private static ChangePasswordCommand Cmd(string oldPw = "OldPass1!", string newPw = "NewPass1!") => new(oldPw, newPw, newPw);

    [Fact]
    public async Task DoiMatKhau_ChuaDangNhap_NemForbidden()
    {
        _currentUser.UserId.Returns(0);

        var act = () => ChangeHandler().Handle(Cmd(), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Theory]
    [InlineData(false, 5)]  // tài khoản bị vô hiệu
    [InlineData(true, 99)]  // không tồn tại
    public async Task DoiMatKhau_UserKhongHopLe_NemNotFound(bool isActive, int userId)
    {
        AddUser(id: userId, configure: u => u.IsActive = isActive);

        var act = () => ChangeHandler().Handle(Cmd(), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("USER_NOT_FOUND");
    }

    [Fact]
    public async Task DoiMatKhau_SaiMatKhauCu_NemValidationVaKhongDoiHash()
    {
        AddUser();

        var act = () => ChangeHandler().Handle(Cmd(oldPw: "Wrong1!"), CancellationToken.None);

        var ex = (await act.Should().ThrowAsync<ValidationException>()).Which;
        ex.Errors.Should().ContainKey("OldPassword");
        (await _context.Users.AsNoTracking().SingleAsync()).PasswordHash.Should().Be("OLD_HASH");
        _passwordHasher.DidNotReceiveWithAnyArgs().Hash(default!);
    }

    [Fact]
    public async Task DoiMatKhau_MatKhauMoiTrungMatKhauCu_NemValidation()
    {
        AddUser();

        var act = () => ChangeHandler().Handle(Cmd(oldPw: "OldPass1!", newPw: "OldPass1!"), CancellationToken.None);

        var ex = (await act.Should().ThrowAsync<ValidationException>()).Which;
        ex.Errors.Should().ContainKey("NewPassword");
        _passwordHasher.DidNotReceiveWithAnyArgs().Hash(default!);
    }

    [Fact]
    public async Task DoiMatKhau_HopLe_DoiHashThuHoiPhienKhacGiuPhienHienTai()
    {
        AddUser();
        AddUser(id: 6);
        _context.UserSessions.AddRange(
            new UserSession { SessionId = "current", UserId = UserId, RefreshToken = "rt-current", ExpiresAt = DateTime.Now.AddDays(1) },
            new UserSession { SessionId = "phone", UserId = UserId, RefreshToken = "rt-phone", ExpiresAt = DateTime.Now.AddDays(1) },
            new UserSession { SessionId = "other-user", UserId = 6, RefreshToken = "rt-other", ExpiresAt = DateTime.Now.AddDays(1) });
        _context.RefreshTokens.AddRange(
            new RefreshToken { UserId = UserId, Token = "rt-current", ExpiresAt = DateTime.UtcNow.AddDays(1) },
            new RefreshToken { UserId = UserId, Token = "rt-phone", ExpiresAt = DateTime.UtcNow.AddDays(1) },
            new RefreshToken { UserId = 6, Token = "rt-other", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        await _context.SaveChangesAsync();

        var result = await ChangeHandler().Handle(Cmd(), CancellationToken.None);

        result.Should().BeTrue();
        var me = await _context.Users.AsNoTracking().SingleAsync(u => u.Id == UserId);
        me.PasswordHash.Should().Be("HASH:NewPass1!");
        me.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));
        (await _context.Users.AsNoTracking().SingleAsync(u => u.Id == 6)).PasswordHash.Should().Be("OLD_HASH");

        var sessions = await _context.UserSessions.AsNoTracking().ToDictionaryAsync(s => s.SessionId);
        sessions["current"].IsRevoked.Should().BeFalse();
        sessions["phone"].IsRevoked.Should().BeTrue();
        sessions["phone"].RevokedBy.Should().Be(UserId);
        sessions["other-user"].IsRevoked.Should().BeFalse();

        var tokens = await _context.RefreshTokens.AsNoTracking().ToDictionaryAsync(t => t.Token);
        tokens["rt-current"].IsRevoked.Should().BeFalse();
        tokens["rt-phone"].IsRevoked.Should().BeTrue();
        tokens["rt-other"].IsRevoked.Should().BeFalse();

        _sessionValidation.Received(1).InvalidateSessionCache("phone");
        _sessionValidation.DidNotReceive().InvalidateSessionCache("current");
    }

    [Fact]
    public async Task DoiMatKhau_KhongCoSessionIdHienTai_ThuHoiToanBoPhienVaToken()
    {
        _currentUser.SessionId.Returns((string?)null);
        AddUser();
        _context.UserSessions.AddRange(
            new UserSession { SessionId = "s1", UserId = UserId, RefreshToken = "rt1", ExpiresAt = DateTime.Now.AddDays(1) },
            new UserSession { SessionId = "s2", UserId = UserId, RefreshToken = "rt2", ExpiresAt = DateTime.Now.AddDays(1) });
        _context.RefreshTokens.AddRange(
            new RefreshToken { UserId = UserId, Token = "rt1", ExpiresAt = DateTime.UtcNow.AddDays(1) },
            new RefreshToken { UserId = UserId, Token = "rt2", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        await _context.SaveChangesAsync();

        await ChangeHandler().Handle(Cmd(), CancellationToken.None);

        (await _context.UserSessions.AsNoTracking().ToListAsync()).Should().OnlyContain(s => s.IsRevoked);
        (await _context.RefreshTokens.AsNoTracking().ToListAsync()).Should().OnlyContain(t => t.IsRevoked);
    }

    // ================= ChangePasswordValidator =================

    [Fact]
    public void ValidatorDoiMatKhau_DuLieuHopLe_KhongCoLoi()
    {
        new ChangePasswordValidator().Validate(Cmd()).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("", "NewPass1!", "NewPass1!", "OldPassword", "Vui lòng nhập mật khẩu cũ.")]
    [InlineData("OldPass1!", "", "", "NewPassword", "Vui lòng nhập mật khẩu mới.")]
    [InlineData("OldPass1!", "Ab1!", "Ab1!", "NewPassword", "Mật khẩu mới phải có tối thiểu 8 ký tự.")]
    [InlineData("OldPass1!", "newpass1!", "newpass1!", "NewPassword", "Mật khẩu mới phải có ít nhất 1 chữ cái viết hoa.")]
    [InlineData("OldPass1!", "NEWPASS1!", "NEWPASS1!", "NewPassword", "Mật khẩu mới phải có ít nhất 1 chữ cái viết thường.")]
    [InlineData("OldPass1!", "NewPassX!", "NewPassX!", "NewPassword", "Mật khẩu mới phải có ít nhất 1 chữ số.")]
    [InlineData("OldPass1!", "NewPass12", "NewPass12", "NewPassword", "Mật khẩu mới phải có ít nhất 1 ký tự đặc biệt.")]
    [InlineData("OldPass1!", "NewPass1!", "", "ConfirmPassword", "Vui lòng nhập lại mật khẩu mới.")]
    [InlineData("OldPass1!", "NewPass1!", "NewPass2!", "ConfirmPassword", "Mật khẩu nhập lại không trùng khớp.")]
    public void ValidatorDoiMatKhau_DuLieuKhongHopLe_BaoDungLoi(string oldPw, string newPw, string confirm, string field, string message)
    {
        var result = new ChangePasswordValidator().Validate(new ChangePasswordCommand(oldPw, newPw, confirm));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == field && e.ErrorMessage == message);
    }

    [Fact]
    public void LenhDoiMatKhau_GiuNguyenGiaTri()
    {
        var cmd = new ChangePasswordCommand("a", "b", "c");

        cmd.Should().BeEquivalentTo(new { OldPassword = "a", NewPassword = "b", ConfirmPassword = "c" });
        cmd.Should().Be(new ChangePasswordCommand("a", "b", "c"));
    }
}
