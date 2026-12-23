using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Infrastructure.Persistence;
using HR.IntegrationTests.Common;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using static HR.IntegrationTests.Authentication.AuthTestSupport;

namespace HR.IntegrationTests.Authentication;

/// <summary>
/// Quên mật khẩu / gửi lại email xác thực với <see cref="IEmailService"/> giả (AUTH-IT-025, 026, 037, 038).
/// Dùng host con (WithWebHostBuilder) của <see cref="HrApiFactory"/>: cùng container MySQL, chỉ thay IEmailService.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class AuthEmailDeliveryIntegrationTests : IAsyncLifetime
{
    private readonly HrApiFactory _factory;
    private readonly RecordingEmailService _emails = new();
    private WebApplicationFactory<Program> _host = null!;
    private HttpClient _client = null!;

    public AuthEmailDeliveryIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        _host = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailService>();
            services.AddSingleton(_emails.CreateProxy());
        }));
        _client = _host.CreateClient();
        _client.DefaultRequestHeaders.Add("X-Forwarded-For", NextIp());

        // Host con chạy lại migrate + DataSeeder khi khởi động: dọn dữ liệu nghiệp vụ SAU khi host đã lên
        await WithDbAsync(TestDatabaseHelper.ResetDatabaseAsync);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _host.DisposeAsync();
    }

    private async Task WithDbAsync(Func<ApplicationDbContext, Task> action)
    {
        using var scope = _host.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private async Task<T> WithDbAsync<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        using var scope = _host.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private Task CreateUserAsync(int id, string email, bool emailVerified) => WithDbAsync(async db =>
    {
        var user = await TestDatabaseHelper.CreateUserAsync(db, id, email, TestRoles.Candidate);
        user.IsEmailVerified = emailVerified;
        await db.SaveChangesAsync();
    });

    private async Task<bool> PostTrueAsync(string route, object body)
    {
        var response = await _client.PostAsJsonAsync(route, body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data;
    }

    /// <summary>[BUG-AUTH-04] Mail gửi qua hàng đợi nền: chờ tiến trình nền gửi xong (tối đa 5 giây).</summary>
    private async Task WaitForEmailsAsync(int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (_emails.Sent.Length < count && DateTime.UtcNow < deadline)
            await Task.Delay(50);
    }

    /// <summary>Chờ đủ lâu để chắc chắn KHÔNG có mail nào được gửi thêm.</summary>
    private static Task SettleAsync() => Task.Delay(500);

    // AUTH-IT-025
    [Fact]
    public async Task QuenMatKhau_EmailTonTai_TraVe200VaGuiMail()
    {
        await CreateUserAsync(821, "forgot.exists@example.com", emailVerified: true);

        (await PostTrueAsync("/api/v1/auth/forgot-password", new { email = "  Forgot.Exists@Example.com " })).Should().BeTrue();

        var user = await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == 821));
        user.PasswordResetToken.Should().HaveLength(64);
        user.PasswordResetTokenExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddHours(1), TimeSpan.FromMinutes(2));

        await WaitForEmailsAsync(1);
        _emails.Sent.Should().ContainSingle();
        var mail = _emails.Sent.Single();
        mail.To.Should().Be("forgot.exists@example.com");
        mail.Body.Should().Contain("/auth/reset-password?token=");
        // DB chỉ lưu hash: token gốc trong mail khác giá trị trong DB
        mail.Body.Should().NotContain(user.PasswordResetToken!);
    }

    // AUTH-IT-026
    [Fact]
    public async Task QuenMatKhau_EmailKhongTonTai_TraVe200GiongNhau()
    {
        await CreateUserAsync(822, "forgot.known@example.com", emailVerified: true);

        var existingResponse = await _client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = "forgot.known@example.com" });
        var unknownResponse = await _client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = "forgot.unknown@example.com" });

        unknownResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        existingResponse.StatusCode.Should().Be(unknownResponse.StatusCode);
        (await unknownResponse.Content.ReadAsStringAsync()).Should().Be(await existingResponse.Content.ReadAsStringAsync());
        await WaitForEmailsAsync(1);
        await SettleAsync();
        _emails.Sent.Should().ContainSingle().Which.To.Should().Be("forgot.known@example.com");
        _emails.Sent.Should().NotContain(m => m.To == "forgot.unknown@example.com");
    }

    // AUTH-IT-037
    [Fact]
    public async Task GuiLaiXacThuc_ChuaXacThuc_TraVe200VaGuiMail()
    {
        await CreateUserAsync(823, "resend.pending@example.com", emailVerified: false);

        (await PostTrueAsync("/api/v1/auth/resend-verification", new { email = "resend.pending@example.com" })).Should().BeTrue();

        var user = await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == 823));
        user.EmailVerificationToken.Should().HaveLength(64);
        user.EmailVerificationTokenExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddHours(24), TimeSpan.FromMinutes(2));
        await WaitForEmailsAsync(1);
        _emails.Sent.Should().ContainSingle().Which.To.Should().Be("resend.pending@example.com");
        _emails.Sent.Single().Body.Should().Contain("/auth/verify-email?token=");
    }

    // AUTH-IT-038
    [Fact]
    public async Task GuiLaiXacThuc_DaXacThucHoacKhongTonTai_TraVe200KhongGuiMail()
    {
        await CreateUserAsync(824, "resend.verified@example.com", emailVerified: true);

        (await PostTrueAsync("/api/v1/auth/resend-verification", new { email = "resend.verified@example.com" })).Should().BeTrue();
        (await PostTrueAsync("/api/v1/auth/resend-verification", new { email = "resend.unknown@example.com" })).Should().BeTrue();

        await SettleAsync();
        _emails.Sent.Should().BeEmpty();
        (await WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == 824))).EmailVerificationToken.Should().BeNull();
    }
}

internal sealed record SentEmail(string To, string Subject, string Body);

/// <summary>IEmailService giả: ghi lại SendEmailAsync thay vì gửi SMTP; mọi hàm gửi mail khác trả true.</summary>
internal sealed class RecordingEmailService
{
    private readonly ConcurrentQueue<SentEmail> _sent = new();

    public SentEmail[] Sent => _sent.ToArray();

    internal void Record(SentEmail mail) => _sent.Enqueue(mail);

    public IEmailService CreateProxy()
    {
        var proxy = DispatchProxy.Create<IEmailService, RecordingEmailProxy>();
        ((RecordingEmailProxy)(object)proxy).Owner = this;
        return proxy;
    }
}

public class RecordingEmailProxy : DispatchProxy
{
    internal RecordingEmailService Owner = null!;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(IEmailService.SendEmailAsync))
        {
            Owner.Record(new SentEmail((string)args![0]!, (string)args[1]!, (string)args[2]!));
        }
        return Task.FromResult(true);
    }
}
