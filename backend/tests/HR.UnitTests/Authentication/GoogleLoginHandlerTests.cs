using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.GoogleLogin;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Authentication;

public class GoogleLoginHandlerTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IJwtService _jwtService = Substitute.For<IJwtService>();
    private readonly IPasswordHasher _passwordHasher = Substitute.For<IPasswordHasher>();
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly IGoogleTokenValidator _validator = Substitute.For<IGoogleTokenValidator>();
    private readonly ISessionValidationService _sessionValidation = Substitute.For<ISessionValidationService>();

    public GoogleLoginHandlerTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _passwordHasher.Hash(Arg.Any<string>()).Returns(ci => "HASH:" + ci.Arg<string>());
        _jwtService.GenerateToken(default, default!, default, default!, default, default!, default!).ReturnsForAnyArgs("ACCESS_JWT");
        _currentUser.ClientIp.Returns("127.0.0.1");
        _currentUser.UserAgent.Returns("Mozilla/5.0 Chrome/120");
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private GoogleLoginCommandHandler Handler() => new(
        _context, _jwtService, _passwordHasher,
        NullLogger<GoogleLoginCommandHandler>.Instance, _currentUser, _validator, _sessionValidation);

    private void SeedCandidateRole(bool includePermissions = true)
    {
        var role = new Role { Id = 7, Name = "CANDIDATE", Level = 5, RoleLevelId = 1, IsActive = true };
        _context.Roles.Add(role);
        if (includePermissions)
        {
            _context.Menus.Add(new Menu { Id = 1, Code = "M1", Name = "Menu 1" });
            _context.Permissions.Add(new Permission { Id = 1, Code = "jobs:view", Name = "View Jobs", MenuId = 1 });
            _context.RolePermissions.Add(new RolePermission { RoleId = 7, PermissionId = 1, DataScope = DataScope.OWN });
        }
        _context.Sites.Add(new Site { Id = 2, Code = "HN", Name = "Hà Nội" });
        _context.SaveChanges();
    }

    [Fact]
    public async Task DangNhapGoogle_TokenCapChoClientIdKhac_NemInvalidGoogleToken()
    {
        _validator.ValidateAsync("tok", Arg.Any<CancellationToken>())
            .Returns<GoogleTokenPayload>(_ => throw new UnauthorizedException("GOOGLE_AUTH_FAILED", "Google Token không hợp lệ."));

        var act = () => Handler().Handle(new GoogleLoginCommand(null, "tok", null, null), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("GOOGLE_AUTH_FAILED");
        (await _context.Users.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DangNhapGoogle_IssuerKhongPhaiGoogle_NemInvalidGoogleToken()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Google:ClientId"] = "client-123" })
            .Build();
        var realValidator = new GoogleTokenValidator(config, NullLogger<GoogleTokenValidator>.Instance);

        var act = () => realValidator.ValidateAsync("not.a.jwt", CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("GOOGLE_AUTH_FAILED");
    }

    [Fact]
    public async Task DangNhapGoogle_GoogleTraLoiKhongThanhCong_NemInvalidGoogleToken()
    {
        _validator.ValidateAsync("expired-tok", Arg.Any<CancellationToken>())
            .Returns<GoogleTokenPayload>(_ => throw new UnauthorizedException("GOOGLE_AUTH_FAILED", "Token hết hạn."));

        var act = () => Handler().Handle(new GoogleLoginCommand(null, "expired-tok", null, null), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("GOOGLE_AUTH_FAILED");
    }

    [Fact]
    public async Task DangNhapGoogle_TokenKhongCoEmail_NemInvalidGoogleToken()
    {
        _validator.ValidateAsync("no-email", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenPayload("", true, "User", "https://pic", "aud", "https://accounts.google.com"));

        var act = () => Handler().Handle(new GoogleLoginCommand(null, "no-email", null, null), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("INVALID_GOOGLE_TOKEN");
    }

    [Fact]
    public async Task DangNhapGoogle_EmailChuaXacThucTaiGoogle_NemUnverifiedGoogleEmail()
    {
        _validator.ValidateAsync("unverified", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenPayload("u@gmail.com", false, "User", null, "aud", "https://accounts.google.com"));

        var act = () => Handler().Handle(new GoogleLoginCommand(null, "unverified", null, null), CancellationToken.None);

        (await act.Should().ThrowAsync<UnauthorizedException>()).Which.Code.Should().Be("UNVERIFIED_GOOGLE_EMAIL");
    }

    [Fact]
    public async Task DangNhapGoogle_EmailMoi_TaoUngVienDaXacThucVaCapToken()
    {
        SeedCandidateRole();
        _validator.ValidateAsync("valid", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenPayload("NewUser@Gmail.com", true, "Nguyễn Văn A", "https://lh3.google.com/a.png", "aud", "https://accounts.google.com"));

        var result = await Handler().Handle(
            new GoogleLoginCommand("spoof@evil.com", "valid", "Spoof Name", "https://evil.com/x.png"),
            CancellationToken.None);

        result.AccessToken.Should().Be("ACCESS_JWT");
        result.RefreshToken.Should().NotBeNullOrWhiteSpace();
        result.User.Email.Should().Be("newuser@gmail.com");
        result.User.FullName.Should().Be("Nguyễn Văn A");
        result.User.AvatarUrl.Should().Be("https://lh3.google.com/a.png");
        result.User.Permissions.Should().Contain("jobs:view");

        var user = await _context.Users.SingleAsync();
        user.IsEmailVerified.Should().BeTrue();
        user.AccountType.Should().Be(AccountType.User);
        user.AvatarUrl.Should().Be("https://lh3.google.com/a.png");
        user.PasswordHash.Should().StartWith("HASH:");
        (await _context.Candidates.SingleAsync()).Id.Should().Be(user.Id);
        (await _context.UserSessions.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task DangNhapGoogle_EmailMoiKhongCoTen_TenLayTuPhanTruocAcong()
    {
        SeedCandidateRole(false);
        _validator.ValidateAsync("valid", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenPayload("abc@gmail.com", true, null, null, "aud", "https://accounts.google.com"));

        var result = await Handler().Handle(new GoogleLoginCommand(null, "valid", null, null), CancellationToken.None);

        result.User.FullName.Should().Be("abc");
    }

    [Fact]
    public async Task DangNhapGoogle_ChuaCoVaiTroUngVien_DungVaiTroDauTienHoacNemNotFound()
    {
        _validator.ValidateAsync("valid", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenPayload("abc@gmail.com", true, "ABC", null, "aud", "https://accounts.google.com"));

        var act = () => Handler().Handle(new GoogleLoginCommand(null, "valid", null, null), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("ROLE_NOT_FOUND");
    }

    [Theory]
    [InlineData(UserStatus.BLOCKED, true)]
    [InlineData(UserStatus.ACTIVE, false)]
    public async Task DangNhapGoogle_TaiKhoanBiKhoa_NemForbidden(UserStatus status, bool isActive)
    {
        SeedCandidateRole(false);
        var u = new User
        {
            Id = 50, Username = "locked@gmail.com", Email = "locked@gmail.com",
            PasswordHash = "OLD_HASH", PhoneNumber = "0", RoleId = 7, Status = status, IsActive = true
        };
        _context.Users.Add(u);
        await _context.SaveChangesAsync();
        if (!isActive)
        {
            u.IsActive = false;
            await _context.SaveChangesAsync();
        }

        _validator.ValidateAsync("valid", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenPayload("locked@gmail.com", true, "Locked", null, "aud", "https://accounts.google.com"));

        var act = () => Handler().Handle(new GoogleLoginCommand(null, "valid", null, null), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("AUTH_ACCOUNT_BLOCKED");
    }

    [Fact]
    public async Task DangNhapGoogle_TaiKhoanCoSanDaXacThuc_DangNhapKhongDoiMatKhau()
    {
        SeedCandidateRole(false);
        _context.Users.Add(new User
        {
            Id = 51, Username = "ok@gmail.com", Email = "ok@gmail.com",
            PasswordHash = "ORIGINAL_HASH", PhoneNumber = "0", RoleId = 7, IsEmailVerified = true
        });
        _context.UserSessions.Add(new UserSession
        {
            SessionId = "S-OLD", UserId = 51, RefreshToken = "RT-OLD", ExpiresAt = DateTime.Now.AddDays(1), IsRevoked = false
        });
        await _context.SaveChangesAsync();

        _validator.ValidateAsync("valid", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenPayload("ok@gmail.com", true, "OK", null, "aud", "https://accounts.google.com"));

        await Handler().Handle(new GoogleLoginCommand(null, "valid", null, null), CancellationToken.None);

        var user = await _context.Users.SingleAsync(u => u.Id == 51);
        user.PasswordHash.Should().Be("ORIGINAL_HASH");
        (await _context.UserSessions.SingleAsync(s => s.SessionId == "S-OLD")).IsRevoked.Should().BeFalse();
    }

    [Fact]
    public async Task DangNhapGoogle_LienKetTaiKhoanChuaXacThuc_HuyMatKhauCuVaThuHoiMoiPhien()
    {
        SeedCandidateRole(false);
        _context.Users.Add(new User
        {
            Id = 52, Username = "victim@gmail.com", Email = "victim@gmail.com",
            PasswordHash = "ATTACKER_HASH", PhoneNumber = "0", RoleId = 7, IsEmailVerified = false,
            EmailVerificationToken = "tok-v", PasswordResetToken = "tok-r"
        });
        _context.UserSessions.Add(new UserSession
        {
            SessionId = "S-ATTACKER", UserId = 52, RefreshToken = "RT-ATTACKER", ExpiresAt = DateTime.Now.AddDays(1), IsRevoked = false
        });
        _context.RefreshTokens.Add(new RefreshToken
        {
            UserId = 52, Token = "RT-ATTACKER", ExpiresAt = DateTime.UtcNow.AddDays(1), IsRevoked = false
        });
        await _context.SaveChangesAsync();

        _validator.ValidateAsync("valid", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenPayload("victim@gmail.com", true, "Victim", "https://lh3.google.com/v.png", "aud", "https://accounts.google.com"));

        await Handler().Handle(new GoogleLoginCommand(null, "valid", null, null), CancellationToken.None);

        var user = await _context.Users.SingleAsync(u => u.Id == 52);
        user.IsEmailVerified.Should().BeTrue();
        user.PasswordHash.Should().NotBe("ATTACKER_HASH");
        user.EmailVerificationToken.Should().BeNull();
        user.PasswordResetToken.Should().BeNull();
        (await _context.UserSessions.SingleAsync(s => s.SessionId == "S-ATTACKER")).IsRevoked.Should().BeTrue();
        (await _context.RefreshTokens.SingleAsync(rt => rt.Token == "RT-ATTACKER")).IsRevoked.Should().BeTrue();
        _sessionValidation.Received(1).InvalidateSessionCache("S-ATTACKER");
    }

    [Fact]
    public async Task DangNhapGoogle_AvatarChiLayTuTokenDaXacMinh()
    {
        SeedCandidateRole(false);
        _context.Users.Add(new User
        {
            Id = 53, Username = "av@gmail.com", Email = "av@gmail.com",
            PasswordHash = "H", PhoneNumber = "0", RoleId = 7, IsEmailVerified = true, AvatarUrl = null
        });
        await _context.SaveChangesAsync();

        _validator.ValidateAsync("valid", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenPayload("av@gmail.com", true, "AV", "https://lh3.google.com/verified.png", "aud", "https://accounts.google.com"));

        await Handler().Handle(new GoogleLoginCommand(null, "valid", null, "https://evil.com/spoof.png"), CancellationToken.None);

        var user = await _context.Users.SingleAsync(u => u.Id == 53);
        user.AvatarUrl.Should().Be("https://lh3.google.com/verified.png");
    }

    [Fact]
    public async Task DangNhapGoogle_NguoiDungDaXoaMem_KhongDangNhapVaoTaiKhoanCu()
    {
        SeedCandidateRole(false);
        _context.Users.Add(new User
        {
            Id = 54, Username = "deleted@gmail.com", Email = "deleted@gmail.com",
            PasswordHash = "H", PhoneNumber = "0", RoleId = 7, DeletedAt = DateTime.Now
        });
        await _context.SaveChangesAsync();

        _validator.ValidateAsync("valid", Arg.Any<CancellationToken>())
            .Returns(new GoogleTokenPayload("deleted@gmail.com", true, "New", null, "aud", "https://accounts.google.com"));

        var result = await Handler().Handle(new GoogleLoginCommand(null, "valid", null, null), CancellationToken.None);

        result.User.Id.Should().NotBe(54);
    }
}
