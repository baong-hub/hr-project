using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Settings;
using HR.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Notifications;

/// <summary>
/// EmailService: sai tài khoản / mật khẩu SMTP thì dừng ngay (không thử lại 5 lần bắt người dùng chờ),
/// chỉ thử lại với lỗi tạm thời; chưa cấu hình SMTP thì trả false ngay.
/// </summary>
public class EmailServiceTests
{
    [Theory]
    [InlineData(535, EmailService.SmtpFailureKind.AuthenticationFailed)]
    [InlineData(530, EmailService.SmtpFailureKind.AuthenticationFailed)]
    [InlineData(550, EmailService.SmtpFailureKind.Permanent)]
    [InlineData(554, EmailService.SmtpFailureKind.Permanent)]
    [InlineData(421, EmailService.SmtpFailureKind.Transient)]
    [InlineData(451, EmailService.SmtpFailureKind.Transient)]
    public void ClassifyFailure_TheoMaTrangThaiSmtp(int statusCode, EmailService.SmtpFailureKind expected)
    {
        var ex = new SmtpException((SmtpStatusCode)statusCode, "smtp error");

        EmailService.ClassifyFailure(ex).Should().Be(expected);
    }

    [Fact]
    public void ClassifyFailure_RotMangKhongPhaiBuocDangNhap_LaLoiTamThoi()
    {
        var ex = new SmtpException("Failure sending mail.", new IOException("Unable to read data from the transport connection: The connection was closed."));

        EmailService.ClassifyFailure(ex).Should().Be(EmailService.SmtpFailureKind.Transient);
    }

    [Fact]
    public async Task SendEmailAsync_MayChuTuChoiDangNhapRoiDongKetNoi_DungNgayKhongThuLai()
    {
        // Arrange: máy chủ SMTP giả cư xử như Gmail khi sai App Password: 535 5.7.8 rồi đóng kết nối
        using var server = new FakeSmtpServer();
        var service = CreateService(server.Port);

        // Act
        var stopwatch = Stopwatch.StartNew();
        var sent = await service.SendEmailAsync("support@example.com", "Test", "<p>Hi</p>");
        stopwatch.Stop();

        // Assert
        sent.Should().BeFalse();
        server.Connections.Should().Be(1, "sai mật khẩu thì thử lại cũng không thành công");
        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), "trước đây phải chờ ~25 giây cho 5 lần thử");
    }

    [Fact]
    public async Task SendEmailAsync_ChuaCauHinhSmtp_TraVeFalseNgay()
    {
        var settings = Substitute.For<IIntegrationSettings>();
        settings.GetAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        var service = new EmailService(NullLogger<EmailService>.Instance, new ConfigurationBuilder().Build(), BuildScopeFactory(settings));

        (await service.SendEmailAsync("support@example.com", "Test", "<p>Hi</p>")).Should().BeFalse();
    }

    private static EmailService CreateService(int port)
    {
        var values = new System.Collections.Generic.Dictionary<string, string?>
        {
            [SystemConfigKeys.SmtpHost] = "127.0.0.1",
            [SystemConfigKeys.SmtpPort] = port.ToString(),
            [SystemConfigKeys.SmtpUsername] = "user@example.com",
            [SystemConfigKeys.SmtpPassword] = "wrongpassword",
            [SystemConfigKeys.SmtpEnableSsl] = "false",
            [SystemConfigKeys.SmtpFromEmail] = "user@example.com",
        };
        var settings = Substitute.For<IIntegrationSettings>();
        settings.GetAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => values.GetValueOrDefault(call.ArgAt<string>(0)));
        return new EmailService(NullLogger<EmailService>.Instance, new ConfigurationBuilder().Build(), BuildScopeFactory(settings));
    }

    private static IServiceScopeFactory BuildScopeFactory(IIntegrationSettings settings)
    {
        var services = new ServiceCollection();
        services.AddSingleton(settings);
        return services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
    }

    /// <summary>Máy chủ SMTP tối giản: nhận AUTH LOGIN/PLAIN, trả 535 rồi đóng kết nối; đếm số kết nối.</summary>
    private sealed class FakeSmtpServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();
        private int _connections;

        public FakeSmtpServer()
        {
            _listener.Start();
            _ = Task.Run(AcceptLoopAsync);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public int Connections => Volatile.Read(ref _connections);

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
                catch { return; }
                Interlocked.Increment(ref _connections);
                _ = Task.Run(() => HandleAsync(client));
            }
        }

        private static async Task HandleAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII);
                await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
                await writer.WriteLineAsync("220 fake.smtp ESMTP");
                string? line;
                while ((line = await reader.ReadLineAsync()) != null)
                {
                    var command = line.ToUpperInvariant();
                    if (command.StartsWith("EHLO") || command.StartsWith("HELO"))
                    {
                        await writer.WriteLineAsync("250-fake.smtp");
                        await writer.WriteLineAsync("250 AUTH LOGIN PLAIN");
                    }
                    else if (command.StartsWith("AUTH LOGIN"))
                    {
                        if (line.Trim().Length <= "AUTH LOGIN".Length)
                        {
                            // Chưa gửi kèm tên đăng nhập: hỏi tên đăng nhập trước
                            await writer.WriteLineAsync("334 VXNlcm5hbWU6");
                            await reader.ReadLineAsync();
                        }
                        await writer.WriteLineAsync("334 UGFzc3dvcmQ6");
                        await reader.ReadLineAsync();
                        await writer.WriteLineAsync("535 5.7.8 Username and Password not accepted.");
                        return; // như Gmail: đóng kết nối sau khi từ chối đăng nhập
                    }
                    else if (command.StartsWith("AUTH"))
                    {
                        await writer.WriteLineAsync("535 5.7.8 Username and Password not accepted.");
                        return;
                    }
                    else if (command.StartsWith("QUIT"))
                    {
                        await writer.WriteLineAsync("221 bye");
                        return;
                    }
                    else
                    {
                        await writer.WriteLineAsync("250 OK");
                    }
                }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
        }
    }
}
