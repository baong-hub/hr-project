using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.ForgotPassword;
using HR.Application.Auth.Commands.ResendVerificationEmail;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Authentication;

/// <summary>
/// [BUG-AUTH-04] Quên mật khẩu / gửi lại xác thực đưa mail vào hàng đợi nền, không chờ SMTP:
/// thời gian phản hồi không phụ thuộc email có tồn tại hay không.
/// </summary>
public class BackgroundEmailQueueTests : IDisposable
{
    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly BackgroundEmailQueue _queue = new();
    private readonly IConfiguration _config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();

    public BackgroundEmailQueueTests()
    {
        _context.Users.AddRange(
            new User { Id = 1, Username = "exists", Email = "exists@example.com", PasswordHash = "x", PhoneNumber = "0", RoleId = 1, IsEmailVerified = true },
            new User { Id = 2, Username = "pending", Email = "pending@example.com", PasswordHash = "x", PhoneNumber = "0", RoleId = 1, IsEmailVerified = false });
        _context.SaveChanges();
    }

    public void Dispose() => _context.Dispose();

    // AUTH-UT-059
    [Fact]
    public async Task QuenMatKhau_GuiEmailKhongDongBo_KhongChoSmtp()
    {
        var handler = new ForgotPasswordCommandHandler(_context, _queue, _config);

        var sw = Stopwatch.StartNew();
        (await handler.Handle(new ForgotPasswordCommand("exists@example.com"), CancellationToken.None)).Should().BeTrue();
        var existing = sw.Elapsed;
        sw.Restart();
        (await handler.Handle(new ForgotPasswordCommand("ghost@example.com"), CancellationToken.None)).Should().BeTrue();

        // SMTP chậm 2 giây không ảnh hưởng: handler chỉ ghi vào hàng đợi
        existing.Should().BeLessThan(TimeSpan.FromSeconds(1));
        _queue.Reader.TryRead(out var mail).Should().BeTrue();
        mail!.ToEmail.Should().Be("exists@example.com");
        mail.HtmlBody.Should().Contain("/auth/reset-password?token=");
        _queue.Reader.TryRead(out _).Should().BeFalse(); // email không tồn tại: không có mail
    }

    // AUTH-UT-090
    [Fact]
    public async Task GuiLaiEmailXacThuc_GuiEmailKhongDongBo_KhongChoSmtp()
    {
        var handler = new ResendVerificationEmailCommandHandler(_context, _queue, _config);

        var sw = Stopwatch.StartNew();
        (await handler.Handle(new ResendVerificationEmailCommand("pending@example.com"), CancellationToken.None)).Should().BeTrue();

        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        _queue.Reader.TryRead(out var mail).Should().BeTrue();
        mail!.ToEmail.Should().Be("pending@example.com");
        mail.HtmlBody.Should().Contain("/auth/verify-email?token=");
    }

    [Fact]
    public async Task TienTrinhNen_GuiMailTrongHangDoiQuaEmailService_LoiMotMailKhongDungHangDoi()
    {
        var emailService = Substitute.For<IEmailService>();
        var sent = new List<string>();
        var allSent = new TaskCompletionSource();
        emailService.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                var to = ci.ArgAt<string>(0);
                if (to == "fail@example.com") throw new InvalidOperationException("SMTP lỗi");
                sent.Add(to);
                if (sent.Count == 2) allSent.TrySetResult();
                return Task.FromResult(true);
            });
        var services = new ServiceCollection().AddScoped(_ => emailService).BuildServiceProvider();
        var worker = new QueuedEmailSenderService(_queue, services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<QueuedEmailSenderService>.Instance);

        await _queue.QueueEmailAsync("a@example.com", "s", "b");
        await _queue.QueueEmailAsync("fail@example.com", "s", "b");
        await _queue.QueueEmailAsync("c@example.com", "s", "b");
        await worker.StartAsync(CancellationToken.None);
        await allSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await worker.StopAsync(CancellationToken.None);

        sent.Should().Equal("a@example.com", "c@example.com");
    }
}
