using HR.Application.Common.Security;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.ForgotPassword;
using HR.Application.Auth.Commands.ResendVerificationEmail;
using HR.Application.Auth.Commands.ResetPasswordWithToken;
using HR.Application.Auth.Commands.VerifyEmail;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Authentication;

/// <summary>
/// Các luồng dùng token gửi qua email: gửi lại email xác thực, quên mật khẩu, đặt lại mật khẩu bằng token, xác thực email.
/// </summary>
public class EmailTokenFlowsCoverageTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IEmailService _emailService = Substitute.For<IEmailService>();
    private readonly IPasswordHasher _passwordHasher = Substitute.For<IPasswordHasher>();
    private readonly ISessionValidationService _sessionValidation = Substitute.For<ISessionValidationService>();

    public EmailTokenFlowsCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _passwordHasher.Hash(Arg.Any<string>()).Returns(ci => "HASH:" + ci.Arg<string>());
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    private async Task<User> SeedUserAsync(int id, string email, Action<User>? configure = null)
    {
        var user = new User
        {
            Id = id,
            Username = "user" + id,
            Email = email,
            PasswordHash = "OLD_HASH",
            PhoneNumber = "0900000000",
            FullName = "Người dùng " + id
        };
        configure?.Invoke(user);
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    // ================= ResendVerificationEmail =================

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task GuiLaiEmailXacThuc_EmailRong_NemBadRequest(string? email)
    {
        var handler = new ResendVerificationEmailCommandHandler(_context, new SyncEmailQueue(_emailService), Config());

        var act = () => handler.Handle(new ResendVerificationEmailCommand(email!), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_EMAIL");
        await _emailService.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task GuiLaiEmailXacThuc_EmailKhongTonTai_TraVeTrueVaKhongGuiEmail()
    {
        var handler = new ResendVerificationEmailCommandHandler(_context, new SyncEmailQueue(_emailService), Config());

        var result = await handler.Handle(new ResendVerificationEmailCommand("ghost@example.com"), CancellationToken.None);

        // Không tiết lộ email có tồn tại hay không
        result.Should().BeTrue();
        await _emailService.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task GuiLaiEmailXacThuc_TaiKhoanDaXoa_TraVeTrueVaKhongSinhToken()
    {
        await SeedUserAsync(1, "deleted@example.com", u => u.DeletedAt = DateTime.Now);
        var handler = new ResendVerificationEmailCommandHandler(_context, new SyncEmailQueue(_emailService), Config());

        var result = await handler.Handle(new ResendVerificationEmailCommand("deleted@example.com"), CancellationToken.None);

        result.Should().BeTrue();
        (await _context.Users.FindAsync(1))!.EmailVerificationToken.Should().BeNull();
        await _emailService.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task GuiLaiEmailXacThuc_EmailDaXacThuc_TraVeTrueVaKhongGuiEmail()
    {
        await SeedUserAsync(1, "verified@example.com", u => u.IsEmailVerified = true);
        var handler = new ResendVerificationEmailCommandHandler(_context, new SyncEmailQueue(_emailService), Config());

        var result = await handler.Handle(new ResendVerificationEmailCommand("verified@example.com"), CancellationToken.None);

        result.Should().BeTrue();
        (await _context.Users.FindAsync(1))!.EmailVerificationToken.Should().BeNull();
        await _emailService.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task GuiLaiEmailXacThuc_EmailChuaXacThuc_SinhTokenMoiVaGuiEmailChuaLienKet()
    {
        await SeedUserAsync(1, "new@example.com", u =>
        {
            u.EmailVerificationToken = TokenHasher.Hash("token-cu");
            u.EmailVerificationTokenExpiresAt = DateTime.UtcNow.AddMinutes(-5);
        });
        var handler = new ResendVerificationEmailCommandHandler(_context, new SyncEmailQueue(_emailService), Config(("Frontend:BaseUrl", "https://hr.example.com/")));

        // Email nhập có khoảng trắng và chữ hoa vẫn phải khớp sau khi chuẩn hoá
        var result = await handler.Handle(new ResendVerificationEmailCommand("  NEW@Example.com "), CancellationToken.None);

        result.Should().BeTrue();
        var user = (await _context.Users.FindAsync(1))!;
        user.EmailVerificationToken.Should().NotBeNullOrEmpty().And.NotBe("token-cu").And.HaveLength(64);
        user.EmailVerificationTokenExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddHours(24), TimeSpan.FromMinutes(1));
        user.IsEmailVerified.Should().BeFalse();

        await _emailService.Received(1).SendEmailAsync(
            "new@example.com",
            Arg.Is<string>(s => s.Contains("Xác thực")),
            Arg.Is<string>(b => b.Contains("https://hr.example.com/auth/verify-email?token=")
                                && b.Contains("Người dùng 1")),
            Arg.Any<CancellationToken>());
        // [BUG-AUTH-03] DB chỉ lưu SHA-256 của token gửi trong email
        var sentToken = LastEmailToken();
        sentToken.Should().HaveLength(64);
        user.EmailVerificationToken.Should().Be(TokenHasher.Hash(sentToken)).And.NotBe(sentToken);
    }

    [Fact]
    public async Task GuiLaiEmailXacThuc_GoiHaiLan_TokenSauKhacTokenTruoc()
    {
        await SeedUserAsync(1, "twice@example.com");
        var handler = new ResendVerificationEmailCommandHandler(_context, new SyncEmailQueue(_emailService), Config());

        await handler.Handle(new ResendVerificationEmailCommand("twice@example.com"), CancellationToken.None);
        var first = (await _context.Users.FindAsync(1))!.EmailVerificationToken;
        await handler.Handle(new ResendVerificationEmailCommand("twice@example.com"), CancellationToken.None);
        var second = (await _context.Users.FindAsync(1))!.EmailVerificationToken;

        second.Should().NotBe(first);
    }

    [Theory]
    [InlineData(null, "https://fallback.example.com/", "https://fallback.example.com/auth/verify-email?token=")]
    [InlineData(null, null, "http://localhost:5173/auth/verify-email?token=")]
    [InlineData("https://primary.example.com", "https://fallback.example.com", "https://primary.example.com/auth/verify-email?token=")]
    public async Task GuiLaiEmailXacThuc_CauHinhFrontendKhacNhau_DungDungBaseUrl(string? baseUrl, string? frontendUrl, string expectedPrefix)
    {
        await SeedUserAsync(1, "cfg@example.com", u => u.FullName = null);
        var pairs = new List<(string, string)>();
        if (baseUrl != null) pairs.Add(("Frontend:BaseUrl", baseUrl));
        if (frontendUrl != null) pairs.Add(("FRONTEND_URL", frontendUrl));
        var handler = new ResendVerificationEmailCommandHandler(_context, new SyncEmailQueue(_emailService), Config(pairs.ToArray()));

        await handler.Handle(new ResendVerificationEmailCommand("cfg@example.com"), CancellationToken.None);

        // FullName rỗng thì lời chào dùng Username
        await _emailService.Received(1).SendEmailAsync("cfg@example.com", Arg.Any<string>(),
            Arg.Is<string>(b => b.Contains(expectedPrefix) && b.Contains("<strong>user1</strong>")), Arg.Any<CancellationToken>());
    }

    // ================= ForgotPassword =================

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public async Task QuenMatKhau_EmailRong_NemBadRequest(string? email)
    {
        var handler = new ForgotPasswordCommandHandler(_context, new SyncEmailQueue(_emailService), Config());

        var act = () => handler.Handle(new ForgotPasswordCommand(email!), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_EMAIL");
    }

    [Fact]
    public async Task QuenMatKhau_EmailKhongTonTai_TraVeTrueVaKhongGuiEmail()
    {
        var handler = new ForgotPasswordCommandHandler(_context, new SyncEmailQueue(_emailService), Config());

        var result = await handler.Handle(new ForgotPasswordCommand("nobody@example.com"), CancellationToken.None);

        result.Should().BeTrue();
        await _emailService.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task QuenMatKhau_TaiKhoanDaXoa_KhongSinhTokenKhongGuiEmail()
    {
        await SeedUserAsync(1, "gone@example.com", u => u.DeletedAt = DateTime.Now);
        var handler = new ForgotPasswordCommandHandler(_context, new SyncEmailQueue(_emailService), Config());

        var result = await handler.Handle(new ForgotPasswordCommand("gone@example.com"), CancellationToken.None);

        result.Should().BeTrue();
        (await _context.Users.FindAsync(1))!.PasswordResetToken.Should().BeNull();
        await _emailService.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task QuenMatKhau_EmailHopLe_SinhTokenNgauNhienHieuLucMotGioVaGuiLienKet()
    {
        await SeedUserAsync(1, "a+b@example.com");
        var handler = new ForgotPasswordCommandHandler(_context, new SyncEmailQueue(_emailService), Config(("FRONTEND_URL", "https://app.example.com/")));

        var result = await handler.Handle(new ForgotPasswordCommand(" A+B@EXAMPLE.COM "), CancellationToken.None);

        result.Should().BeTrue();
        var user = (await _context.Users.FindAsync(1))!;
        // 32 byte ngẫu nhiên -> 64 ký tự hex
        user.PasswordResetToken.Should().MatchRegex("^[0-9A-F]{64}$");
        user.PasswordResetTokenExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddHours(1), TimeSpan.FromMinutes(1));
        await _emailService.Received(1).SendEmailAsync("a+b@example.com", Arg.Any<string>(),
            Arg.Is<string>(b => b.Contains("https://app.example.com/auth/reset-password?token=") && b.Contains("&email=a%2Bb%40example.com")),
            Arg.Any<CancellationToken>());
        var sentToken = LastEmailToken();
        sentToken.Should().MatchRegex("^[0-9A-F]{64}$");
        user.PasswordResetToken.Should().Be(TokenHasher.Hash(sentToken)).And.NotBe(sentToken);
    }

    [Fact]
    public async Task QuenMatKhau_UserChuaCoHoTen_LoiChaoDungUsername()
    {
        await SeedUserAsync(1, "noname@example.com", u => u.FullName = null);
        var handler = new ForgotPasswordCommandHandler(_context, new SyncEmailQueue(_emailService), Config());

        await handler.Handle(new ForgotPasswordCommand("noname@example.com"), CancellationToken.None);

        await _emailService.Received(1).SendEmailAsync("noname@example.com", Arg.Any<string>(),
            Arg.Is<string>(b => b.Contains("<strong>user1</strong>") && b.Contains("http://localhost:5173/auth/reset-password?token=")),
            Arg.Any<CancellationToken>());
    }

    private string LastEmailToken()
    {
        var body = (string)_emailService.ReceivedCalls()
            .Last(c => c.GetMethodInfo().Name == "SendEmailAsync").GetArguments()[2]!;
        return System.Text.RegularExpressions.Regex.Match(body, @"token=([0-9A-Za-z]+)").Groups[1].Value;
    }

    // AUTH-UT-071 [BUG-AUTH-03]
    [Fact]
    public async Task DatLaiMatKhau_TokenLuuDangBam_SoSanhTheoHash()
    {
        await SeedUserAsync(1, "hash@example.com");
        await new ForgotPasswordCommandHandler(_context, new SyncEmailQueue(_emailService), Config())
            .Handle(new ForgotPasswordCommand("hash@example.com"), CancellationToken.None);
        var sentToken = LastEmailToken();
        var stored = (await _context.Users.FindAsync(1))!.PasswordResetToken;
        stored.Should().NotBe(sentToken, "DB không lưu token gốc");

        // Giá trị băm lấy từ DB không dùng được làm token
        var reset = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);
        var withHash = () => reset.Handle(new ResetPasswordWithTokenCommand("hash@example.com", stored!, "NewPass123"), CancellationToken.None);
        (await withHash.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");

        (await reset.Handle(new ResetPasswordWithTokenCommand("hash@example.com", sentToken, "NewPass123"), CancellationToken.None))
            .Should().BeTrue();
        (await _context.Users.FindAsync(1))!.PasswordHash.Should().Be("HASH:NewPass123");
    }

    // AUTH-UT-067 [BUG-AUTH-03]
    [Fact]
    public async Task DatLaiMatKhau_TokenKhongCoHanSuDung_NemInvalidToken()
    {
        await SeedUserAsync(1, "user@example.com", u =>
        {
            u.PasswordResetToken = TokenHasher.Hash("TOKEN");
            u.PasswordResetTokenExpiresAt = null;
            u.PasswordHash = "OLD_HASH";
        });
        var handler = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);

        var act = () => handler.Handle(new ResetPasswordWithTokenCommand("user@example.com", "TOKEN", "NewPass123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");
        (await _context.Users.FindAsync(1))!.PasswordHash.Should().Be("OLD_HASH");
    }

    // AUTH-UT-082 [BUG-AUTH-03]
    [Fact]
    public async Task XacThucEmail_TokenKhongCoHanSuDung_NemTokenKhongHopLe()
    {
        await SeedUserAsync(1, "user@example.com", u =>
        {
            u.EmailVerificationToken = TokenHasher.Hash("TOKEN");
            u.EmailVerificationTokenExpiresAt = null;
        });
        var handler = new VerifyEmailCommandHandler(_context);

        var act = () => handler.Handle(new VerifyEmailCommand("TOKEN"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");
        (await _context.Users.FindAsync(1))!.IsEmailVerified.Should().BeFalse();
    }

    [Fact]
    public async Task QuenMatKhau_GuiYeuCauLanHai_TokenCuMatHieuLuc()
    {
        await SeedUserAsync(1, "repeat@example.com");
        var forgot = new ForgotPasswordCommandHandler(_context, new SyncEmailQueue(_emailService), Config());
        await forgot.Handle(new ForgotPasswordCommand("repeat@example.com"), CancellationToken.None);
        var oldToken = LastEmailToken();
        await forgot.Handle(new ForgotPasswordCommand("repeat@example.com"), CancellationToken.None);

        var reset = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);
        var act = () => reset.Handle(new ResetPasswordWithTokenCommand("repeat@example.com", oldToken, "NewPass123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");
    }

    // ================= ResetPasswordWithToken =================

    [Theory]
    [InlineData("", "token")]
    [InlineData("  ", "token")]
    [InlineData(null, "token")]
    [InlineData("user@example.com", "")]
    [InlineData("user@example.com", " ")]
    [InlineData("user@example.com", null)]
    public async Task DatLaiMatKhau_ThieuEmailHoacToken_NemBadRequest(string? email, string? token)
    {
        var handler = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);

        var act = () => handler.Handle(new ResetPasswordWithTokenCommand(email!, token!, "NewPass123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_REQUEST");
    }

    [Fact]
    public async Task DatLaiMatKhau_EmailKhongTonTai_NemInvalidToken()
    {
        var handler = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);

        var act = () => handler.Handle(new ResetPasswordWithTokenCommand("ghost@example.com", "ABC", "NewPass123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");
    }

    [Fact]
    public async Task DatLaiMatKhau_UserChuaYeuCauReset_NemInvalidToken()
    {
        await SeedUserAsync(1, "user@example.com");
        var handler = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);

        var act = () => handler.Handle(new ResetPasswordWithTokenCommand("user@example.com", "ANY", "NewPass123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");
    }

    [Theory]
    [InlineData("SAI_TOKEN")]
    [InlineData("TOKEN_DUNG_")] // dài hơn token thật 1 ký tự
    [InlineData("TOKEN_DUN")]   // là tiền tố của token thật
    [InlineData("token_dung")]  // khác hoa thường
    public async Task DatLaiMatKhau_TokenSai_NemInvalidTokenVaKhongDoiMatKhau(string wrongToken)
    {
        await SeedUserAsync(1, "user@example.com", u =>
        {
            u.PasswordResetToken = TokenHasher.Hash("TOKEN_DUNG");
            u.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddMinutes(30);
        });
        var handler = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);

        var act = () => handler.Handle(new ResetPasswordWithTokenCommand("user@example.com", wrongToken, "NewPass123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");
        var user = (await _context.Users.FindAsync(1))!;
        user.PasswordHash.Should().Be("OLD_HASH");
        user.PasswordResetToken.Should().Be(TokenHasher.Hash("TOKEN_DUNG"));
    }

    [Fact]
    public async Task DatLaiMatKhau_TokenCuaUserKhac_NemInvalidToken()
    {
        await SeedUserAsync(1, "victim@example.com", u => { u.PasswordResetToken = TokenHasher.Hash("TOKEN_VICTIM"); u.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddMinutes(30); });
        await SeedUserAsync(2, "attacker@example.com", u => { u.PasswordResetToken = TokenHasher.Hash("TOKEN_ATTACKER"); u.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddMinutes(30); });
        var handler = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);

        // Kẻ gian dùng token hợp lệ của chính mình để đặt lại mật khẩu nạn nhân
        var act = () => handler.Handle(new ResetPasswordWithTokenCommand("victim@example.com", "TOKEN_ATTACKER", "NewPass123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");
        (await _context.Users.FindAsync(1))!.PasswordHash.Should().Be("OLD_HASH");
    }

    [Fact]
    public async Task DatLaiMatKhau_TaiKhoanDaXoa_NemInvalidToken()
    {
        await SeedUserAsync(1, "deleted@example.com", u =>
        {
            u.DeletedAt = DateTime.Now;
            u.PasswordResetToken = TokenHasher.Hash("TOKEN");
            u.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddMinutes(30);
        });
        var handler = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);

        var act = () => handler.Handle(new ResetPasswordWithTokenCommand("deleted@example.com", "TOKEN", "NewPass123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");
    }

    [Fact]
    public async Task DatLaiMatKhau_TokenHetHan_NemTokenExpiredVaKhongDoiMatKhau()
    {
        await SeedUserAsync(1, "user@example.com", u =>
        {
            u.PasswordResetToken = TokenHasher.Hash("TOKEN");
            u.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddSeconds(-1);
        });
        var handler = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);

        var act = () => handler.Handle(new ResetPasswordWithTokenCommand("user@example.com", "TOKEN", "NewPass123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("TOKEN_EXPIRED");
        (await _context.Users.FindAsync(1))!.PasswordHash.Should().Be("OLD_HASH");
        _passwordHasher.DidNotReceiveWithAnyArgs().Hash(default!);
    }

    [Fact]
    public async Task DatLaiMatKhau_TokenHopLe_DoiMatKhauXoaTokenVaThuHoiMoiPhien()
    {
        await SeedUserAsync(1, "user@example.com", u =>
        {
            u.PasswordResetToken = TokenHasher.Hash("TOKEN");
            u.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddMinutes(30);
        });
        await SeedUserAsync(2, "other@example.com");
        _context.UserSessions.AddRange(
            new UserSession { SessionId = "s1", UserId = 1, RefreshToken = "rt1", ExpiresAt = DateTime.Now.AddDays(1) },
            new UserSession { SessionId = "s2", UserId = 1, RefreshToken = "rt2", ExpiresAt = DateTime.Now.AddDays(1) },
            new UserSession { SessionId = "s-other", UserId = 2, RefreshToken = "rt-other", ExpiresAt = DateTime.Now.AddDays(1) });
        _context.RefreshTokens.AddRange(
            new RefreshToken { UserId = 1, Token = "rt1", ExpiresAt = DateTime.UtcNow.AddDays(1) },
            new RefreshToken { UserId = 1, Token = "rt2", ExpiresAt = DateTime.UtcNow.AddDays(1) },
            new RefreshToken { UserId = 2, Token = "rt-other", ExpiresAt = DateTime.UtcNow.AddDays(1) });
        await _context.SaveChangesAsync();
        var handler = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);

        var result = await handler.Handle(new ResetPasswordWithTokenCommand(" USER@example.com", "TOKEN", "NewPass123"), CancellationToken.None);

        result.Should().BeTrue();
        var user = (await _context.Users.FindAsync(1))!;
        user.PasswordHash.Should().Be("HASH:NewPass123");
        user.PasswordResetToken.Should().BeNull();
        user.PasswordResetTokenExpiresAt.Should().BeNull();

        // Mọi phiên + refresh token của user bị thu hồi, user khác không bị ảnh hưởng
        var sessions = await _context.UserSessions.AsNoTracking().ToListAsync();
        sessions.Where(s => s.UserId == 1).Should().OnlyContain(s => s.IsRevoked && s.RevokedBy == 1);
        sessions.Single(s => s.UserId == 2).IsRevoked.Should().BeFalse();
        var tokens = await _context.RefreshTokens.AsNoTracking().ToListAsync();
        tokens.Where(t => t.UserId == 1).Should().OnlyContain(t => t.IsRevoked);
        tokens.Single(t => t.UserId == 2).IsRevoked.Should().BeFalse();
        _sessionValidation.Received(1).InvalidateSessionCache("s1");
        _sessionValidation.Received(1).InvalidateSessionCache("s2");
        _sessionValidation.DidNotReceive().InvalidateSessionCache("s-other");
    }

    [Fact]
    public async Task DatLaiMatKhau_DungLaiTokenDaSuDung_NemInvalidToken()
    {
        await SeedUserAsync(1, "user@example.com", u =>
        {
            u.PasswordResetToken = TokenHasher.Hash("TOKEN");
            u.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddMinutes(30);
        });
        var handler = new ResetPasswordWithTokenCommandHandler(_context, _passwordHasher, _sessionValidation);
        await handler.Handle(new ResetPasswordWithTokenCommand("user@example.com", "TOKEN", "FirstPass123"), CancellationToken.None);

        var act = () => handler.Handle(new ResetPasswordWithTokenCommand("user@example.com", "TOKEN", "SecondPass123"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");
        (await _context.Users.FindAsync(1))!.PasswordHash.Should().Be("HASH:FirstPass123");
    }

    // ================= ResetPasswordWithTokenValidator =================

    [Fact]
    public void ValidatorDatLaiMatKhau_DuLieuHopLe_KhongCoLoi()
    {
        var result = new ResetPasswordWithTokenValidator().Validate(new ResetPasswordWithTokenCommand("user@example.com", "TOKEN", "StrongPass1"));

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("", "TOKEN", "StrongPass1", "Email")]
    [InlineData("khong-phai-email", "TOKEN", "StrongPass1", "Email")]
    [InlineData("user@example.com", "", "StrongPass1", "Token")]
    [InlineData("user@example.com", "TOKEN", "", "NewPassword")]
    [InlineData("user@example.com", "TOKEN", "Ab1", "NewPassword")]                // quá ngắn
    [InlineData("user@example.com", "TOKEN", "alllowercase1", "NewPassword")]      // thiếu chữ hoa
    [InlineData("user@example.com", "TOKEN", "ALLUPPERCASE1", "NewPassword")]      // thiếu chữ thường
    [InlineData("user@example.com", "TOKEN", "NoDigitsHere", "NewPassword")]       // thiếu chữ số
    public void ValidatorDatLaiMatKhau_DuLieuKhongHopLe_BaoLoiDungTruong(string email, string token, string password, string expectedField)
    {
        var result = new ResetPasswordWithTokenValidator().Validate(new ResetPasswordWithTokenCommand(email, token, password));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == expectedField);
    }

    [Fact]
    public void ValidatorDatLaiMatKhau_MatKhauQuaDai_BaoLoi()
    {
        var result = new ResetPasswordWithTokenValidator().Validate(
            new ResetPasswordWithTokenCommand("user@example.com", "TOKEN", "Aa1" + new string('x', 48)));

        result.Errors.Should().Contain(e => e.PropertyName == "NewPassword");
    }

    // ================= VerifyEmail =================

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public async Task XacThucEmail_TokenRong_NemBadRequest(string? token)
    {
        var handler = new VerifyEmailCommandHandler(_context);

        var act = () => handler.Handle(new VerifyEmailCommand(token!), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_TOKEN");
    }

    [Fact]
    public async Task XacThucEmail_TokenKhongTonTai_NemNotFound()
    {
        await SeedUserAsync(1, "user@example.com", u => u.EmailVerificationToken = TokenHasher.Hash("REAL"));
        var handler = new VerifyEmailCommandHandler(_context);

        var act = () => handler.Handle(new VerifyEmailCommand("FAKE"), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("USER_NOT_FOUND");
        (await _context.Users.FindAsync(1))!.IsEmailVerified.Should().BeFalse();
    }

    [Fact]
    public async Task XacThucEmail_TaiKhoanDaXoa_NemNotFound()
    {
        await SeedUserAsync(1, "user@example.com", u => { u.EmailVerificationToken = TokenHasher.Hash("TOKEN"); u.DeletedAt = DateTime.Now; });
        var handler = new VerifyEmailCommandHandler(_context);

        var act = () => handler.Handle(new VerifyEmailCommand("TOKEN"), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task XacThucEmail_TokenHetHan_NemTokenExpiredVaChuaXacThuc()
    {
        await SeedUserAsync(1, "user@example.com", u =>
        {
            u.EmailVerificationToken = TokenHasher.Hash("TOKEN");
            u.EmailVerificationTokenExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        });
        var handler = new VerifyEmailCommandHandler(_context);

        var act = () => handler.Handle(new VerifyEmailCommand("TOKEN"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("TOKEN_EXPIRED");
        (await _context.Users.FindAsync(1))!.IsEmailVerified.Should().BeFalse();
    }

    [Fact]
    public async Task XacThucEmail_DungLaiTokenDaDung_NemNotFound()
    {
        await SeedUserAsync(1, "user@example.com", u =>
        {
            u.EmailVerificationToken = TokenHasher.Hash("TOKEN");
            u.EmailVerificationTokenExpiresAt = DateTime.UtcNow.AddHours(1);
        });
        var handler = new VerifyEmailCommandHandler(_context);
        (await handler.Handle(new VerifyEmailCommand("TOKEN"), CancellationToken.None)).Should().BeTrue();

        var act = () => handler.Handle(new VerifyEmailCommand("TOKEN"), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
        var user = (await _context.Users.FindAsync(1))!;
        user.IsEmailVerified.Should().BeTrue();
        user.EmailVerificationTokenExpiresAt.Should().BeNull();
    }
}
