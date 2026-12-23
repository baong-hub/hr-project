using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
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
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace HR.UnitTests.Notifications;

/// <summary>NOTI-UT-030..037: EmailService.SendEmailAsync với máy chủ SMTP giả, và nội dung template.</summary>
public class EmailServiceSmtpTests
{
    private static Dictionary<string, string?> SmtpValues(int port, string password = "secret", string? fromEmail = "from@example.com") => new()
    {
        [SystemConfigKeys.SmtpHost] = "127.0.0.1",
        [SystemConfigKeys.SmtpPort] = port.ToString(),
        [SystemConfigKeys.SmtpUsername] = "user@example.com",
        [SystemConfigKeys.SmtpPassword] = password,
        [SystemConfigKeys.SmtpEnableSsl] = "false",
        [SystemConfigKeys.SmtpFromEmail] = fromEmail,
    };

    private static EmailService CreateService(Dictionary<string, string?> values, IConfiguration? configuration = null)
    {
        var settings = Substitute.For<IIntegrationSettings>();
        settings.GetAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call => values.GetValueOrDefault(call.ArgAt<string>(0)));
        return CreateService(settings, configuration);
    }

    private static EmailService CreateService(IIntegrationSettings settings, IConfiguration? configuration = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(settings);
        return new EmailService(NullLogger<EmailService>.Instance, configuration ?? new ConfigurationBuilder().Build(),
            services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
    }

    // NOTI-UT-030
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task SendEmailAsync_NguoiNhanRong_TraFalseKhongKetNoi(string to)
    {
        using var server = new ScriptedSmtpServer();
        var service = CreateService(SmtpValues(server.Port));

        (await service.SendEmailAsync(to, "S", "<p>b</p>")).Should().BeFalse();
        server.Connections.Should().Be(0);
    }

    // NOTI-UT-031
    [Fact]
    public async Task SendEmailAsync_DocCauHinhLoi_LuiVeAppsettings()
    {
        using var server = new ScriptedSmtpServer();
        var settings = Substitute.For<IIntegrationSettings>();
        settings.GetAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("db down"));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Smtp:Host"] = "127.0.0.1",
            ["Smtp:Port"] = server.Port.ToString(),
            ["Smtp:Username"] = "cfg@example.com",
            ["Smtp:Password"] = "pw",
            ["Smtp:EnableSsl"] = "false",
        }).Build();

        var sent = await CreateService(settings, configuration).SendEmailAsync("to@example.com", "S", "<p>b</p>");

        sent.Should().BeTrue();
        server.Messages.Should().HaveCount(1);
    }

    // NOTI-UT-032
    [Fact]
    public async Task SendEmailAsync_ThanhCong_DungFromVaMatKhauBoDauCach()
    {
        using var server = new ScriptedSmtpServer();
        var service = CreateService(SmtpValues(server.Port, password: "abcd efgh", fromEmail: ""));

        var sent = await service.SendEmailAsync("to@example.com", "S", "<p>b</p>");

        sent.Should().BeTrue();
        server.MailFrom.Should().ContainSingle().Which.Should().Contain("user@example.com");
        server.Passwords.Should().ContainSingle().Which.Should().Be("abcdefgh");
    }

    // NOTI-UT-033
    [Fact]
    public async Task SendEmailAsync_LoiVinhVien550_KhongThuLai()
    {
        using var server = new ScriptedSmtpServer(_ => "550 5.1.1 mailbox unavailable");
        var service = CreateService(SmtpValues(server.Port));

        (await service.SendEmailAsync("to@example.com", "S", "<p>b</p>")).Should().BeFalse();
        server.Connections.Should().Be(1);
    }

    // NOTI-UT-034
    [Fact]
    public async Task SendEmailAsync_LoiTamThoiRoiThanhCong_ThuLai()
    {
        using var server = new ScriptedSmtpServer(conn => conn == 1 ? "421 4.3.2 service not available" : null);
        var service = CreateService(SmtpValues(server.Port));

        (await service.SendEmailAsync("to@example.com", "S", "<p>b</p>")).Should().BeTrue();
        server.Connections.Should().Be(2);
        server.Messages.Should().HaveCount(1);
    }

    // NOTI-UT-035
    [Fact]
    public async Task SendEmailAsync_HuyGiuaChung_NemOperationCanceled()
    {
        using var server = new ScriptedSmtpServer(_ => "421 4.3.2 service not available");
        var service = CreateService(SmtpValues(server.Port));
        using var cts = new CancellationTokenSource();
        server.OnRejected = () => cts.Cancel(); // huỷ ngay sau lần lỗi đầu, trong lúc chờ backoff

        var act = () => service.SendEmailAsync("to@example.com", "S", "<p>b</p>", cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private sealed class CapturingEmailService()
        : EmailService(NullLogger<EmailService>.Instance, new ConfigurationBuilder().Build(),
            new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>())
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = [];

        public override Task<bool> SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
        {
            Sent.Add((toEmail, subject, htmlBody));
            return Task.FromResult(true);
        }
    }

    // NOTI-UT-036
    [Theory]
    [InlineData("SHORTLISTED", "Phù hợp hồ sơ (Shortlisted)")]
    [InlineData("INTERVIEW", "Mời phỏng vấn (Interview)")]
    [InlineData("OFFER", "Đề xuất nhận việc (Job Offer)")]
    [InlineData("HIRED", "Đã tuyển dụng (Hired)")]
    [InlineData("REJECTED", "Chưa phù hợp (Rejected)")]
    [InlineData("WITHDRAWN", "WITHDRAWN")]
    public async Task SendApplicationStatusEmailAsync_TheoTrangThai_DungTieuDeVaNoiDung(string status, string label)
    {
        var service = new CapturingEmailService();

        await service.SendApplicationStatusEmailAsync("cand@example.com", "Nguyen An", "Lap trinh vien .NET", "Cong ty Hamo", status, null);

        var (to, subject, body) = service.Sent.Single();
        to.Should().Be("cand@example.com");
        subject.Should().Contain("Lap trinh vien .NET").And.Contain("Cong ty Hamo");
        body.Should().Contain($"Trạng thái mới: {label}");
    }

    // NOTI-UT-037
    [Fact]
    public async Task CacTemplateEmail_GoiSendEmailAsyncVoiNguoiNhanDung()
    {
        var s = new CapturingEmailService();
        var start = new DateTime(2026, 12, 25, 9, 0, 0);
        const string to = "cand@example.com", name = "Nguyen An", job = "Lap trinh vien .NET", company = "Cong ty Hamo";

        await s.SendShortlistNotificationAsync(to, name, job, company);
        await s.SendInterviewInvitationAsync(to, name, job, company, start, start.AddHours(1), "ONLINE", "https://meet/x", null);
        await s.SendOfferLetterEmailAsync(to, name, job, company, "20.000.000", start, null);
        await s.SendAssessmentInvitationAsync(to, name, job, company, "Bai test C#", "QUIZ", 60, 70, 5);
        await s.SendAssessmentResultEmailAsync(to, name, job, company, "Bai test C#", 80, 70, true);
        await s.SendDetailedOfferLetterEmailAsync(to, name, job, company, 7, job, 20_000_000, 1_000_000, "MONTHLY", "VND",
            2, 85, start, start.AddDays(7), "Ha Noi", null, null);
        await s.SendOfferResponseNotificationAsync(to, "HR Hamo", name, job, company, "ACCEPT", null, null, null);
        await s.SendJobInvitationEmailAsync(to, name, job, company, "HR", null, "https://x/jobs/1");

        s.Sent.Should().HaveCount(8);
        foreach (var (recipient, subject, body) in s.Sent)
        {
            recipient.Should().Be(to, $"email '{subject}' gửi đúng người nhận");
            (subject + body).Should().Contain(job, $"email '{subject}' có tiêu đề tin / vị trí");
            body.Should().Contain(name, $"email '{subject}' có tên người nhận/ứng viên");
        }
    }

    /// <summary>
    /// Máy chủ SMTP giả: quảng bá AUTH LOGIN, ghi lại mật khẩu, MAIL FROM, thư nhận được.
    /// <paramref name="rejectFor"/> trả mã lỗi (vd. "550 ...") để từ chối lệnh MAIL FROM của kết nối thứ n (1-based), null = chấp nhận.
    /// </summary>
    private sealed class ScriptedSmtpServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();
        private readonly Func<int, string?> _rejectFor;
        private int _connections;

        public ScriptedSmtpServer(Func<int, string?>? rejectFor = null)
        {
            _rejectFor = rejectFor ?? (_ => null);
            _listener.Start();
            _ = Task.Run(AcceptLoopAsync);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public int Connections => Volatile.Read(ref _connections);
        public ConcurrentQueue<string> Passwords { get; } = new();
        public ConcurrentQueue<string> MailFrom { get; } = new();
        public ConcurrentQueue<string> Messages { get; } = new();
        public Action? OnRejected { get; set; }

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
                catch { return; }
                var n = Interlocked.Increment(ref _connections);
                _ = Task.Run(() => HandleAsync(client, n));
            }
        }

        private static string Decode(string? b64)
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(b64?.Trim() ?? "")); }
            catch { return b64 ?? ""; }
        }

        private async Task HandleAsync(TcpClient client, int connection)
        {
            using (client)
            {
                try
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
                            await writer.WriteLineAsync("250 AUTH LOGIN");
                        }
                        else if (command.StartsWith("AUTH LOGIN"))
                        {
                            if (line.Trim().Length <= "AUTH LOGIN".Length)
                            {
                                await writer.WriteLineAsync("334 VXNlcm5hbWU6");
                                await reader.ReadLineAsync();
                            }
                            await writer.WriteLineAsync("334 UGFzc3dvcmQ6");
                            Passwords.Enqueue(Decode(await reader.ReadLineAsync()));
                            await writer.WriteLineAsync("235 2.7.0 Authentication successful");
                        }
                        else if (command.StartsWith("MAIL FROM"))
                        {
                            var reject = _rejectFor(connection);
                            if (reject != null)
                            {
                                await writer.WriteLineAsync(reject);
                                OnRejected?.Invoke();
                                continue;
                            }
                            MailFrom.Enqueue(line);
                            await writer.WriteLineAsync("250 OK");
                        }
                        else if (command.StartsWith("DATA"))
                        {
                            await writer.WriteLineAsync("354 End data with <CR><LF>.<CR><LF>");
                            var data = new StringBuilder();
                            string? dataLine;
                            while ((dataLine = await reader.ReadLineAsync()) != null && dataLine != ".")
                            {
                                data.AppendLine(dataLine);
                            }
                            Messages.Enqueue(data.ToString());
                            await writer.WriteLineAsync("250 OK queued");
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
                catch
                {
                    // client ngắt kết nối giữa chừng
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
