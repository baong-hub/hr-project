using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.Login;
using HR.Application.Auth.Commands.RefreshToken;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Authentication;

/// <summary>Đăng nhập bằng email/mật khẩu và xoay vòng refresh token.</summary>
public class LoginRefreshCoverageTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IPasswordHasher _passwordHasher = Substitute.For<IPasswordHasher>();
    private readonly IJwtService _jwtService = Substitute.For<IJwtService>();
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public LoginRefreshCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _passwordHasher.Verify("Correct123", "HASH").Returns(true);
        _jwtService.GenerateToken(default, default!, default, default!, default, default!, default!).ReturnsForAnyArgs("ACCESS_TOKEN");
        _currentUser.ClientIp.Returns("203.0.113.7");
        _currentUser.UserAgent.Returns("Mozilla/5.0 (Windows NT 10.0) Chrome/120");

        _context.RoleLevels.Add(new RoleLevel { Id = 1, Level = 4, Name = "Cấp 4" });
        _context.Roles.AddRange(
            new Role { Id = 1, Name = "Nhà tuyển dụng", Level = 4, RoleLevelId = 1 },
            new Role { Id = 2, Name = "Kiểm duyệt", Level = 2, RoleLevelId = 1 },
            new Role { Id = 3, Name = "Vai trò tắt", Level = 0, RoleLevelId = 1, IsActive = false });
        _context.Permissions.AddRange(
            new Permission { Id = 1, Code = "jobs:view", Name = "a", MenuId = 1 },
            new Permission { Id = 2, Code = "jobs:create", Name = "b", MenuId = 1 },
            new Permission { Id = 3, Code = "system:config", Name = "c", MenuId = 1 },
            new Permission { Id = 4, Code = "legacy:off", Name = "d", MenuId = 1, IsActive = false });
        _context.Menus.Add(new Menu { Id = 1, Code = "M", Name = "M" });
        _context.RolePermissions.AddRange(
            new RolePermission { RoleId = 1, PermissionId = 1 },
            new RolePermission { RoleId = 2, PermissionId = 2 },
            new RolePermission { RoleId = 3, PermissionId = 3 },
            new RolePermission { RoleId = 1, PermissionId = 4 });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private User AddUser(int id, string email, Action<User>? configure = null)
    {
        var user = new User
        {
            Id = id,
            Username = email,
            Email = email,
            PasswordHash = "HASH",
            PhoneNumber = "0900000000",
            FullName = "Nguyễn Văn A",
            RoleId = 1
        };
        configure?.Invoke(user);
        _context.Users.Add(user);
        _context.SaveChanges();
        return user;
    }

    private sealed record TokenCall(int UserId, string Username, int MinRoleLevel, List<string> Roles, List<string> Permissions, string? SessionId, int PermissionsVersion);

    // Lấy tham số của lần gọi GenerateToken duy nhất
    private TokenCall SingleTokenCall()
    {
        var args = _jwtService.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(IJwtService.GenerateToken)).GetArguments();
        ((int)args[2]!).Should().Be(0);
        ((IEnumerable<int>)args[3]!).Should().BeEmpty();
        args[7].Should().BeNull();
        args[9].Should().BeNull();
        return new TokenCall((int)args[0]!, (string)args[1]!, (int)args[4]!, ((IEnumerable<string>)args[5]!).ToList(),
            ((IEnumerable<string>)args[6]!).ToList(), (string?)args[8], (int)args[10]!);
    }

    private LoginHandler Login() => new(_context, _passwordHasher, _jwtService, _currentUser);
    private RefreshTokenHandler Refresh() => new(_context, _jwtService, _currentUser);

    // ================= Login =================

    [Fact]
    public async Task DangNhap_EmailKhongTonTai_NemInvalidCredentials()
    {
        var act = () => Login().Handle(new LoginCommand("ghost@example.com", "Correct123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("AUTH_INVALID_CREDENTIALS");
    }

    [Fact]
    public async Task DangNhap_SaiMatKhau_CungMaLoiVaThongDiepVoiEmailKhongTonTai()
    {
        AddUser(1, "user@example.com");

        var wrongPassword = await Assert.ThrowsAsync<BadRequestException>(
            () => Login().Handle(new LoginCommand("user@example.com", "Wrong123"), CancellationToken.None));
        var unknownEmail = await Assert.ThrowsAsync<BadRequestException>(
            () => Login().Handle(new LoginCommand("ghost@example.com", "Wrong123"), CancellationToken.None));

        // Không để lộ email nào tồn tại (user enumeration)
        wrongPassword.Code.Should().Be(unknownEmail.Code);
        wrongPassword.Message.Should().Be(unknownEmail.Message);
        (await _context.RefreshTokens.CountAsync()).Should().Be(0);
        (await _context.UserSessions.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(UserStatus.BLOCKED, true)]
    [InlineData(UserStatus.ACTIVE, false)]
    public async Task DangNhap_TaiKhoanBiKhoaHoacVoHieu_NemForbidden(UserStatus status, bool isActive)
    {
        AddUser(1, "user@example.com", u => { u.Status = status; u.IsActive = isActive; });

        var act = () => Login().Handle(new LoginCommand("user@example.com", "Correct123"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("AUTH_ACCOUNT_BLOCKED");
        (await _context.RefreshTokens.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DangNhap_TaiKhoanBiKhoaNhungSaiMatKhau_VanBaoSaiThongTin()
    {
        AddUser(1, "user@example.com", u => u.Status = UserStatus.BLOCKED);

        // Không tiết lộ trạng thái khoá khi chưa chứng minh được mật khẩu
        var act = () => Login().Handle(new LoginCommand("user@example.com", "Wrong123"), CancellationToken.None);

        await act.Should().ThrowAsync<BadRequestException>();
    }

    [Fact]
    public async Task DangNhap_HopLe_TaoRefreshTokenPhienVaAccessTokenVoiQuyenCuaVaiTroDangKichHoat()
    {
        AddUser(1, "user@example.com");
        _context.UserRoles.AddRange(new UserRole { UserId = 1, RoleId = 2 }, new UserRole { UserId = 1, RoleId = 3 });
        await _context.SaveChangesAsync();

        var result = await Login().Handle(new LoginCommand("  USER@Example.COM ", "Correct123"), CancellationToken.None);

        result.AccessToken.Should().Be("ACCESS_TOKEN");
        result.RefreshToken.Should().MatchRegex("^[0-9a-f]{32}$");
        result.User.Id.Should().Be(1);
        result.User.Email.Should().Be("user@example.com");
        result.User.Role.Should().Be("Nhà tuyển dụng");
        result.User.FullName.Should().Be("Nguyễn Văn A");
        // Vai trò tắt (3) và quyền tắt (4) không được cấp
        result.User.Permissions.Should().BeEquivalentTo(["jobs:view", "jobs:create"]);

        var token = await _context.RefreshTokens.SingleAsync();
        token.Token.Should().Be(result.RefreshToken);
        token.UserId.Should().Be(1);
        token.IsRevoked.Should().BeFalse();
        token.ExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddDays(7), TimeSpan.FromMinutes(1));

        var session = await _context.UserSessions.SingleAsync();
        session.UserId.Should().Be(1);
        session.RefreshToken.Should().Be(result.RefreshToken);
        session.IpAddress.Should().Be("203.0.113.7");
        session.DeviceName.Should().Be("Chrome trên Windows");

        var call = SingleTokenCall();
        call.UserId.Should().Be(1);
        call.Username.Should().Be("user@example.com");
        call.MinRoleLevel.Should().Be(2); // cấp cao nhất trong các vai trò đang kích hoạt (vai trò tắt cấp 0 bị bỏ qua)
        call.Roles.Should().Equal("Nhà tuyển dụng", "Kiểm duyệt");
        call.Permissions.Should().BeEquivalentTo(["jobs:view", "jobs:create"]);
        call.SessionId.Should().Be(session.SessionId);
        call.PermissionsVersion.Should().Be(0);
    }

    public static IEnumerable<object?[]> DisplayNameCases()
    {
        // FullName, Candidate.FullName, Company.Name, expected
        yield return ["Tên Riêng", "Tên UV", "Công ty", "Tên Riêng"];
        yield return ["  ", "Tên UV", "Công ty", "Tên UV"];
        yield return [null, null, "Công ty X", "Công ty X"];
        yield return [null, null, null, "someone"];
    }

    [Theory]
    [MemberData(nameof(DisplayNameCases))]
    public async Task DangNhap_TenHienThi_LayTheoThuTuUuTien(string? fullName, string? candidateName, string? companyName, string expected)
    {
        AddUser(1, "someone@example.com", u => u.FullName = fullName);
        if (candidateName != null) _context.Candidates.Add(new Candidate { Id = 1, FullName = candidateName });
        if (companyName != null)
        {
            _context.Companies.Add(new Company { Id = 5, Code = "C5", Name = companyName });
            _context.Employers.Add(new Employer { Id = 1, UserId = 1, CompanyId = 5 });
        }
        await _context.SaveChangesAsync();

        var result = await Login().Handle(new LoginCommand("someone@example.com", "Correct123"), CancellationToken.None);

        result.User.FullName.Should().Be(expected);
    }

    [Theory]
    [InlineData("user.png", "cand.png", "logo-url.png", "logo.png", "user.png", "logo-url.png")]
    [InlineData(null, "cand.png", "logo-url.png", "logo.png", "cand.png", "logo-url.png")]
    [InlineData(null, null, "logo-url.png", "logo.png", "logo-url.png", "logo-url.png")]
    [InlineData(null, null, null, "logo.png", null, "logo.png")]
    public async Task DangNhap_AnhDaiDienVaLogoCongTy_LayTheoThuTuUuTien(
        string? userAvatar, string? candidateAvatar, string? logoUrl, string? logo, string? expectedAvatar, string? expectedLogo)
    {
        AddUser(1, "emp@example.com", u => u.AvatarUrl = userAvatar);
        if (candidateAvatar != null) _context.Candidates.Add(new Candidate { Id = 1, FullName = "UV", AvatarUrl = candidateAvatar });
        _context.Companies.Add(new Company { Id = 5, Code = "C5", Name = "Công ty", LogoUrl = logoUrl, Logo = logo });
        _context.Employers.Add(new Employer { Id = 1, UserId = 1, CompanyId = 5 });
        await _context.SaveChangesAsync();

        var result = await Login().Handle(new LoginCommand("emp@example.com", "Correct123"), CancellationToken.None);

        result.User.AvatarUrl.Should().Be(expectedAvatar);
        result.User.CompanyLogoUrl.Should().Be(expectedLogo);
        result.User.CompanyName.Should().Be("Công ty");
        result.User.CompanyId.Should().Be(5);
    }

    [Fact]
    public async Task DangNhap_KhongCoVaiTroNaoDangKichHoat_MinRoleLevelThapNhatVaKhongCoQuyen()
    {
        AddUser(1, "user@example.com", u => u.RoleId = 3);

        var result = await Login().Handle(new LoginCommand("user@example.com", "Correct123"), CancellationToken.None);

        result.User.Permissions.Should().BeEmpty();
        result.User.CompanyName.Should().BeNull();
        result.User.CompanyId.Should().BeNull();
        var call = SingleTokenCall();
        call.MinRoleLevel.Should().Be(5);
        call.Roles.Should().BeEmpty();
    }

    [Fact]
    public async Task DangNhap_NhaTuyenDungChuaGanCongTy_KhongCoThongTinCongTyVaTenLayTuEmail()
    {
        AddUser(1, "recruiter@example.com", u => u.FullName = null);
        _context.Employers.Add(new Employer { Id = 1, UserId = 1, CompanyId = null });
        await _context.SaveChangesAsync();

        var result = await Login().Handle(new LoginCommand("recruiter@example.com", "Correct123"), CancellationToken.None);

        result.User.FullName.Should().Be("recruiter");
        result.User.CompanyName.Should().BeNull();
        result.User.CompanyLogoUrl.Should().BeNull();
        result.User.CompanyId.Should().BeNull();
        result.User.AvatarUrl.Should().BeNull();
    }

    [Fact]
    public async Task DangNhap_HaiLan_TaoHaiPhienVaRefreshTokenKhacNhau()
    {
        AddUser(1, "user@example.com");

        var first = await Login().Handle(new LoginCommand("user@example.com", "Correct123"), CancellationToken.None);
        var second = await Login().Handle(new LoginCommand("user@example.com", "Correct123"), CancellationToken.None);

        first.RefreshToken.Should().NotBe(second.RefreshToken);
        (await _context.UserSessions.Select(s => s.SessionId).Distinct().CountAsync()).Should().Be(2);
    }

    // ================= RefreshToken =================

    // AUTH-UT-005 [BUG-AUTH-10]
    [Fact]
    public async Task DangNhap_TaiKhoanDaXoaMem_NemInvalidCredentials()
    {
        AddUser(1, "user@example.com", u => { u.DeletedAt = DateTime.Now; u.IsActive = true; u.Status = UserStatus.ACTIVE; });

        var act = () => Login().Handle(new LoginCommand("user@example.com", "Correct123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("AUTH_INVALID_CREDENTIALS");
        (await _context.UserSessions.CountAsync()).Should().Be(0);
        (await _context.RefreshTokens.CountAsync()).Should().Be(0);
    }

    // AUTH-UT-019 [BUG-AUTH-10]
    [Fact]
    public async Task LamMoiToken_TaiKhoanDaXoaMem_NemUnauthorized()
    {
        await SeedTokenAsync(configureUser: u => { u.DeletedAt = DateTime.Now; u.IsActive = true; });

        var act = () => Refresh().Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("AUTH_INVALID_REFRESH_TOKEN");
        (await _context.RefreshTokens.AsNoTracking().CountAsync()).Should().Be(1, "không cấp token mới");
        _jwtService.ReceivedCalls().Should().BeEmpty();
    }

    // AUTH-UT-112 [BUG-AUTH-10]
    [Theory]
    [InlineData(false, false)] // tài khoản bị vô hiệu
    [InlineData(true, true)]   // tài khoản đã xoá mềm (IsActive vẫn true)
    public async Task ThongTinToi_TaiKhoanDaKhoaHoacXoa_NemUnauthorized(bool isActive, bool deleted)
    {
        AddUser(1, "me@example.com", u => { u.IsActive = isActive; u.DeletedAt = deleted ? DateTime.Now : null; });
        _currentUser.UserId.Returns(1);
        var handler = new HR.Application.Auth.Queries.GetCurrentUserInfo.GetCurrentUserInfoQueryHandler(_context, _currentUser);

        var act = () => handler.Handle(new HR.Application.Auth.Queries.GetCurrentUserInfo.GetCurrentUserInfoQuery(), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("AUTH_USER_NOT_FOUND");
    }

    [Fact]
    public async Task ThongTinToi_TaiKhoanHoatDong_TraVeThongTin()
    {
        AddUser(1, "me@example.com");
        _currentUser.UserId.Returns(1);
        var handler = new HR.Application.Auth.Queries.GetCurrentUserInfo.GetCurrentUserInfoQueryHandler(_context, _currentUser);

        var info = await handler.Handle(new HR.Application.Auth.Queries.GetCurrentUserInfo.GetCurrentUserInfoQuery(), CancellationToken.None);

        info.Id.Should().Be(1);
        info.Email.Should().Be("me@example.com");
    }

    private async Task<(User User, RefreshToken Token)> SeedTokenAsync(Action<RefreshToken>? configureToken = null, Action<User>? configureUser = null)
    {
        var user = AddUser(1, "user@example.com", configureUser);
        var token = new RefreshToken { UserId = 1, Token = "OLD_RT", ExpiresAt = DateTime.UtcNow.AddDays(3) };
        configureToken?.Invoke(token);
        _context.RefreshTokens.Add(token);
        await _context.SaveChangesAsync();
        return (user, token);
    }

    [Fact]
    public async Task LamMoiToken_TokenKhongTonTai_NemUnauthorized()
    {
        await SeedTokenAsync();

        var act = () => Refresh().Handle(new RefreshTokenCommand("KHONG_CO"), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("AUTH_INVALID_REFRESH_TOKEN");
    }

    [Fact]
    public async Task LamMoiToken_TokenDaThuHoi_NemUnauthorized()
    {
        await SeedTokenAsync(t => t.IsRevoked = true);

        var act = () => Refresh().Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("AUTH_INVALID_REFRESH_TOKEN");
    }

    [Fact]
    public async Task LamMoiToken_TokenHetHan_NemUnauthorized()
    {
        await SeedTokenAsync(t => t.ExpiresAt = DateTime.UtcNow.AddSeconds(-1));

        var act = () => Refresh().Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("AUTH_INVALID_REFRESH_TOKEN");
    }

    [Theory]
    [InlineData(UserStatus.BLOCKED, true)]
    [InlineData(UserStatus.ACTIVE, false)]
    public async Task LamMoiToken_TaiKhoanBiKhoa_NemForbiddenVaKhongCapTokenMoi(UserStatus status, bool isActive)
    {
        await SeedTokenAsync(configureUser: u => { u.Status = status; u.IsActive = isActive; });

        var act = () => Refresh().Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("AUTH_ACCOUNT_BLOCKED");
        (await _context.RefreshTokens.AsNoTracking().CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task LamMoiToken_PhienBiThuHoi_NemSessionRevokedVaKhongLuuTokenMoi()
    {
        await SeedTokenAsync();
        _context.UserSessions.Add(new UserSession { SessionId = "S1", UserId = 1, RefreshToken = "OLD_RT", ExpiresAt = DateTime.Now.AddDays(3), IsRevoked = true });
        await _context.SaveChangesAsync();

        var act = () => Refresh().Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("AUTH_SESSION_REVOKED");
        (await _context.RefreshTokens.AsNoTracking().CountAsync()).Should().Be(1);
        _jwtService.DidNotReceiveWithAnyArgs().GenerateToken(default, default!, default, default!, default, default!, default!);
    }

    [Fact]
    public async Task LamMoiToken_CoPhien_XoayTokenGiuNguyenSessionId()
    {
        await SeedTokenAsync();
        var lastActive = DateTime.Now.AddHours(-3);
        _context.UserSessions.Add(new UserSession
        {
            SessionId = "S1", UserId = 1, RefreshToken = "OLD_RT", ExpiresAt = DateTime.Now.AddDays(1),
            LastActiveAt = lastActive, PermissionsVersion = 4
        });
        await _context.SaveChangesAsync();

        var result = await Refresh().Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        result.AccessToken.Should().Be("ACCESS_TOKEN");
        result.RefreshToken.Should().NotBe("OLD_RT").And.MatchRegex("^[0-9a-f]{32}$");
        result.User.Id.Should().Be(1);
        result.User.Email.Should().Be("user@example.com");
        result.User.Role.Should().Be("Nhà tuyển dụng");
        result.User.Permissions.Should().BeEquivalentTo(["jobs:view"]);

        var tokens = await _context.RefreshTokens.AsNoTracking().ToListAsync();
        tokens.Single(t => t.Token == "OLD_RT").IsRevoked.Should().BeTrue();
        var newToken = tokens.Single(t => t.Token == result.RefreshToken);
        newToken.IsRevoked.Should().BeFalse();
        newToken.ExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddDays(7), TimeSpan.FromMinutes(1));

        var session = await _context.UserSessions.AsNoTracking().SingleAsync();
        session.SessionId.Should().Be("S1");
        session.RefreshToken.Should().Be(result.RefreshToken);
        session.LastActiveAt.Should().BeAfter(lastActive);
        session.ExpiresAt.Should().BeCloseTo(DateTime.Now.AddDays(7), TimeSpan.FromMinutes(1));

        var call = SingleTokenCall();
        call.UserId.Should().Be(1);
        call.MinRoleLevel.Should().Be(4);
        call.SessionId.Should().Be("S1");
        call.PermissionsVersion.Should().Be(4);
    }

    [Fact]
    public async Task LamMoiToken_KhongCoPhien_TaoPhienMoi()
    {
        await SeedTokenAsync();

        var result = await Refresh().Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        var session = await _context.UserSessions.AsNoTracking().SingleAsync();
        session.UserId.Should().Be(1);
        session.RefreshToken.Should().Be(result.RefreshToken);
        session.IpAddress.Should().Be("203.0.113.7");
        SingleTokenCall().SessionId.Should().Be(session.SessionId);
    }

    [Fact]
    public async Task LamMoiToken_DungLaiTokenCuSauKhiXoay_NemUnauthorized()
    {
        await SeedTokenAsync();
        await Refresh().Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        var reuse = () => Refresh().Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        (await reuse.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("AUTH_INVALID_REFRESH_TOKEN");
    }

    [Fact]
    public async Task LamMoiToken_DungLaiTokenDaXoay_ThuHoiCaPhienVaTokenMoi()
    {
        await SeedTokenAsync();
        var sessionValidation = Substitute.For<ISessionValidationService>();
        var handler = new RefreshTokenHandler(_context, _jwtService, _currentUser, sessionValidation);
        var rotated = await handler.Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        var reuse = () => handler.Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        (await reuse.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("AUTH_INVALID_REFRESH_TOKEN");
        var session = await _context.UserSessions.AsNoTracking().SingleAsync();
        session.IsRevoked.Should().BeTrue();
        var newToken = await _context.RefreshTokens.AsNoTracking().SingleAsync(t => t.Token == rotated.RefreshToken);
        newToken.IsRevoked.Should().BeTrue();
        sessionValidation.Received(1).InvalidateSessionCache(session.SessionId);
    }

    // AUTH-UT-007
    [Fact]
    public async Task DangNhap_EmailHoaThuongVaKhoangTrang_VanDangNhapDuoc()
    {
        AddUser(1, "a@x.com");

        var result = await Login().Handle(new LoginCommand("  A@X.COM ", "Correct123"), CancellationToken.None);

        result.User.Id.Should().Be(1);
        result.User.Email.Should().Be("a@x.com");
        (await _context.UserSessions.CountAsync()).Should().Be(1);
    }

    // AUTH-UT-025
    [Fact]
    public async Task LamMoiToken_TraVeQuyenTheoVaiTroDangKichHoat()
    {
        await SeedTokenAsync();
        _context.UserRoles.Add(new UserRole { UserId = 1, RoleId = 2 });
        _context.UserSessions.Add(new UserSession { SessionId = "S1", UserId = 1, RefreshToken = "OLD_RT", ExpiresAt = DateTime.Now.AddDays(3), PermissionsVersion = 3 });
        await _context.SaveChangesAsync();
        // Vai trò phụ "Kiểm duyệt" bị tắt sau khi đăng nhập
        var role = await _context.Roles.SingleAsync(r => r.Id == 2);
        role.IsActive = false;
        await _context.SaveChangesAsync();

        var result = await Refresh().Handle(new RefreshTokenCommand("OLD_RT"), CancellationToken.None);

        result.User.Permissions.Should().BeEquivalentTo(["jobs:view"]);
        var call = SingleTokenCall();
        call.Permissions.Should().NotContain("jobs:create");
        call.Roles.Should().NotContain("Kiểm duyệt");
        call.SessionId.Should().Be("S1");
        call.PermissionsVersion.Should().Be(3);
    }

    // ================= GetCurrentUserInfo =================

    private HR.Application.Auth.Queries.GetCurrentUserInfo.GetCurrentUserInfoQueryHandler Me() => new(_context, _currentUser);

    // AUTH-UT-109
    [Theory]
    [InlineData(99)]
    [InlineData(0)]
    public async Task ThongTinToi_UserKhongTonTai_NemUnauthorized(int userId)
    {
        AddUser(1, "me@example.com");
        _currentUser.UserId.Returns(userId);

        var act = () => Me().Handle(new HR.Application.Auth.Queries.GetCurrentUserInfo.GetCurrentUserInfoQuery(), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("AUTH_USER_NOT_FOUND");
    }

    // AUTH-UT-110
    [Fact]
    public async Task ThongTinToi_UngVien_TraVeTenAnhVaQuyenHieuLuc()
    {
        AddUser(1, "uv@example.com", u => { u.FullName = null; u.AvatarUrl = null; });
        _context.Candidates.Add(new Candidate { Id = 1, FullName = "Ứng Viên B", AvatarUrl = "/avatars/b.png" });
        _context.UserRoles.Add(new UserRole { UserId = 1, RoleId = 3 }); // vai trò tắt không góp quyền
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(1);

        var info = await Me().Handle(new HR.Application.Auth.Queries.GetCurrentUserInfo.GetCurrentUserInfoQuery(), CancellationToken.None);

        info.FullName.Should().Be("Ứng Viên B");
        info.AvatarUrl.Should().Be("/avatars/b.png");
        info.Role.Should().Be("Nhà tuyển dụng");
        info.Permissions.Should().BeEquivalentTo(["jobs:view"]);
        info.CompanyId.Should().BeNull();
    }

    // AUTH-UT-111
    [Fact]
    public async Task ThongTinToi_NhaTuyenDung_TraVeThongTinCongTy()
    {
        AddUser(1, "ntd@example.com");
        _context.Companies.Add(new Company { Id = 5, Code = "C5", Name = "Công ty Z", LogoUrl = null, Logo = "/logos/z.png" });
        _context.Employers.Add(new Employer { Id = 1, UserId = 1, CompanyId = 5 });
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(1);

        var info = await Me().Handle(new HR.Application.Auth.Queries.GetCurrentUserInfo.GetCurrentUserInfoQuery(), CancellationToken.None);

        info.CompanyId.Should().Be(5);
        info.CompanyName.Should().Be("Công ty Z");
        info.CompanyLogoUrl.Should().Be("/logos/z.png");
    }
}
