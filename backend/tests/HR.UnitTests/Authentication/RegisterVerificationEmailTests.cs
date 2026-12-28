using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.RegisterCandidate;
using HR.Application.Auth.Commands.RegisterEmployer;
using HR.Application.Auth.Commands.VerifyEmail;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Security;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Authentication;

/// <summary>
/// BUG-FLOW-01: đăng ký bằng email/mật khẩu (ứng viên và nhà tuyển dụng) phải cấp mã xác thực
/// và gửi thư xác thực ngay; liên kết trong thư dùng được với POST /auth/verify-email.
/// </summary>
public class RegisterVerificationEmailTests : IDisposable
{
    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly IPasswordHasher _passwordHasher = Substitute.For<IPasswordHasher>();
    private readonly IBackgroundEmailQueue _emailQueue = Substitute.For<IBackgroundEmailQueue>();
    private readonly IConfiguration _config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Frontend:BaseUrl"] = "https://hr.test/" })
        .Build();
    private readonly List<(string To, string Subject, string Body)> _sent = new();

    public RegisterVerificationEmailTests()
    {
        _passwordHasher.Hash(Arg.Any<string>()).Returns("hashed");
        _emailQueue.QueueEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                _sent.Add((ci.ArgAt<string>(0), ci.ArgAt<string>(1), ci.ArgAt<string>(2)));
                return ValueTask.CompletedTask;
            });
        _context.Roles.AddRange(new Role { Id = 1, Name = "CANDIDATE" }, new Role { Id = 2, Name = "EMPLOYER" });
        _context.Sites.Add(new Site { Id = 1, Code = "MAIN", Name = "Main" });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private RegisterCandidateHandler CandidateHandler() => new(_context, _passwordHasher, _emailQueue, _config);
    private RegisterEmployerHandler EmployerHandler() => new(_context, _passwordHasher, _emailQueue, _config);

    private static RegisterCandidateCommand CandidateCmd(string email = " UV@Example.com ", string name = "Trần Thị B") =>
        new(email, "Strong123", "0912345678", name);

    private static RegisterEmployerCommand EmployerCmd(string email = "ntd@example.com") =>
        new(email, "Strong123", "Nguyễn Văn A", "0912345678", "Giám đốc", "Công ty ABC");

    private static string TokenFrom(string body)
    {
        var m = Regex.Match(body, @"https://hr\.test/auth/verify-email\?token=([0-9a-f]+)");
        m.Success.Should().BeTrue("thư phải chứa liên kết xác thực tới frontend");
        return m.Groups[1].Value;
    }

    [Fact]
    public async Task DangKyUngVien_GuiMotThuXacThucVaLuuHashCuaMa()
    {
        var dto = await CandidateHandler().Handle(CandidateCmd(), CancellationToken.None);

        _sent.Should().ContainSingle();
        var mail = _sent[0];
        mail.To.Should().Be("uv@example.com");
        mail.Subject.Should().Contain("Xác thực");
        mail.Body.Should().Contain("Trần Thị B");

        var token = TokenFrom(mail.Body);
        var user = await _context.Users.SingleAsync(u => u.Id == dto.Id);
        user.IsEmailVerified.Should().BeFalse();
        user.EmailVerificationToken.Should().Be(TokenHasher.Hash(token), "DB chỉ lưu SHA-256 của mã gửi trong thư");
        user.EmailVerificationTokenExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddHours(24), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task DangKyNhaTuyenDung_CungGuiThuXacThuc()
    {
        var dto = await EmployerHandler().Handle(EmployerCmd(), CancellationToken.None);

        _sent.Should().ContainSingle().Which.To.Should().Be("ntd@example.com");
        var user = await _context.Users.SingleAsync(u => u.Id == dto.Id);
        user.EmailVerificationToken.Should().Be(TokenHasher.Hash(TokenFrom(_sent[0].Body)));
    }

    [Fact]
    public async Task LienKetTrongThuDangKy_XacThucDuocEmail()
    {
        var dto = await CandidateHandler().Handle(CandidateCmd(), CancellationToken.None);
        var token = TokenFrom(_sent.Single().Body);

        var ok = await new VerifyEmailCommandHandler(_context).Handle(new VerifyEmailCommand(token), CancellationToken.None);

        ok.Should().BeTrue();
        var user = await _context.Users.SingleAsync(u => u.Id == dto.Id);
        user.IsEmailVerified.Should().BeTrue();
        user.EmailVerificationToken.Should().BeNull();
    }

    [Fact]
    public async Task DangKyTrungEmail_KhongGuiThu()
    {
        await CandidateHandler().Handle(CandidateCmd(), CancellationToken.None);
        _sent.Clear();

        var act = () => EmployerHandler().Handle(EmployerCmd("uv@example.com"), CancellationToken.None);

        await act.Should().ThrowAsync<ConflictException>();
        _sent.Should().BeEmpty();
    }

    [Fact]
    public async Task TenCoKyTuHtml_DuocThoatTrongThu()
    {
        await CandidateHandler().Handle(CandidateCmd(name: "<b>Hacker</b> & Co"), CancellationToken.None);

        var body = _sent.Single().Body;
        body.Should().Contain("&lt;b&gt;Hacker&lt;/b&gt; &amp; Co").And.NotContain("<b>Hacker</b>");
    }

    [Fact]
    public async Task HaiTaiKhoan_NhanHaiMaKhacNhau()
    {
        await CandidateHandler().Handle(CandidateCmd("a@example.com"), CancellationToken.None);
        await CandidateHandler().Handle(CandidateCmd("b@example.com"), CancellationToken.None);

        _sent.Select(m => TokenFrom(m.Body)).Distinct().Should().HaveCount(2);
    }
}
