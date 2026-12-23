using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Infrastructure.Persistence;
using HR.IntegrationTests.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace HR.IntegrationTests.Contact;

/// <summary>
/// CONT-IT-001..007: POST /api/v1/contact. Dùng host con (WithWebHostBuilder) của <see cref="HrApiFactory"/>:
/// cùng container MySQL, IEmailService giả (ghi nhận + trả kết quả cấu hình được), Support:Email = support@hr.test.
/// Host con có bộ đếm rate limit riêng; mỗi test dùng IP riêng (X-Forwarded-For).
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class ContactControllerIntegrationTests : IAsyncLifetime
{
    private static int _ipCounter;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HrApiFactory _factory;
    private readonly ContactEmailRecorder _emails = new();
    private WebApplicationFactory<Program> _host = null!;

    public ContactControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        _host = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Support:Email", "support@hr.test");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailService>();
                services.AddSingleton(_emails.CreateProxy());
            });
        });
        _ = _host.Services; // khởi động host (migrate + DataSeeder) trước khi dọn dữ liệu
        await WithDbAsync(TestDatabaseHelper.ResetDatabaseAsync);
    }

    public async Task DisposeAsync() => await _host.DisposeAsync();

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

    private HttpClient AnonymousClient()
    {
        var client = _host.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", $"198.51.100.{Interlocked.Increment(ref _ipCounter) % 250 + 1}");
        return client;
    }

    private static object ValidBody(string message = "Tôi cần hỗ trợ đăng nhập.") => new
    {
        fullName = " Nguyễn Văn A ",
        email = "User@Example.com",
        phone = "0901 234 567",
        topic = "SUPPORT",
        message,
    };

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync(), Json);

    // CONT-IT-001
    [Fact]
    public async Task Post_KhachGuiHopLe_Tra200VaLuuDb()
    {
        var response = await AnonymousClient().PostAsJsonAsync("/api/v1/contact", ValidBody());

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var data = (await BodyAsync(response)).GetProperty("data");
        var id = data.GetProperty("id").GetInt32();
        id.Should().BeGreaterThan(0);
        data.GetProperty("emailSent").GetBoolean().Should().BeTrue();

        var rows = await WithDbAsync(db => db.ContactRequests.AsNoTracking().ToListAsync());
        var row = rows.Should().ContainSingle().Subject;
        row.Id.Should().Be(id);
        row.FullName.Should().Be("Nguyễn Văn A");
        row.Email.Should().Be("user@example.com");
        row.UserId.Should().BeNull();
        row.Status.Should().Be("NEW");
        row.IpAddress.Should().NotBeNullOrEmpty();
        _emails.Sent.Should().ContainSingle().Which.Should().Be("support@hr.test");
    }

    // CONT-IT-002
    [Fact]
    public async Task Post_NguoiDungDaDangNhap_GanUserId()
    {
        await WithDbAsync(db => TestDatabaseHelper.CreateCandidateAsync(db, 50));
        var identity = await _factory.GetIdentityAsync(50);
        var client = AnonymousClient();
        identity.ApplyTo(client.DefaultRequestHeaders);

        var response = await client.PostAsJsonAsync("/api/v1/contact", ValidBody());

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await WithDbAsync(db => db.ContactRequests.AsNoTracking().SingleAsync())).UserId.Should().Be(50);
    }

    // CONT-IT-003
    [Fact]
    public async Task Post_DuLieuKhongHopLe_Tra400VaKhongLuu()
    {
        var response = await AnonymousClient().PostAsJsonAsync("/api/v1/contact", new
        {
            fullName = "Nguyễn Văn A", email = "abc", topic = "OTHER", message = "ngắn",
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = (await BodyAsync(response)).GetProperty("error");
        error.GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
        error.GetProperty("details").EnumerateArray().Select(d => d.GetProperty("field").GetString())
            .Should().Contain(["Email", "Message", "Topic"]);
        (await WithDbAsync(db => db.ContactRequests.CountAsync())).Should().Be(0);
    }

    // CONT-IT-004
    [Fact]
    public async Task Post_NoiDungQua4000KyTu_Tra400()
    {
        var response = await AnonymousClient().PostAsJsonAsync("/api/v1/contact", ValidBody(new string('a', 4001)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await BodyAsync(response)).GetProperty("error").GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
        (await WithDbAsync(db => db.ContactRequests.CountAsync())).Should().Be(0);
    }

    // CONT-IT-005
    [Fact]
    public async Task Post_GuiEmailThatBai_Tra200EmailSentFalse()
    {
        _emails.Result = false;

        var response = await AnonymousClient().PostAsJsonAsync("/api/v1/contact", ValidBody());

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await BodyAsync(response)).GetProperty("data").GetProperty("emailSent").GetBoolean().Should().BeFalse();
        (await WithDbAsync(db => db.ContactRequests.CountAsync())).Should().Be(1);
    }

    // CONT-IT-006
    [Fact]
    public async Task Post_Vuot20YeuCauMotPhut_Tra429()
    {
        var client = AnonymousClient();
        var statuses = new System.Collections.Generic.List<HttpStatusCode>();

        for (var i = 0; i < 21; i++)
        {
            statuses.Add((await client.PostAsJsonAsync("/api/v1/contact", ValidBody())).StatusCode);
        }

        statuses.Take(20).Should().AllSatisfy(s => s.Should().Be(HttpStatusCode.OK));
        statuses[20].Should().Be(HttpStatusCode.TooManyRequests);
        (await WithDbAsync(db => db.ContactRequests.CountAsync())).Should().Be(20);
    }

    // CONT-IT-007
    [Fact]
    public async Task Post_BodyRong_Tra400()
    {
        var response = await AnonymousClient().PostAsync("/api/v1/contact",
            new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        (await WithDbAsync(db => db.ContactRequests.CountAsync())).Should().Be(0);
    }
}

/// <summary>IEmailService giả cho Contact: ghi lại người nhận của SendEmailAsync và trả <see cref="Result"/>.</summary>
internal sealed class ContactEmailRecorder
{
    private readonly ConcurrentQueue<string> _sent = new();

    public bool Result { get; set; } = true;

    public string[] Sent => _sent.ToArray();

    internal void Record(string to) => _sent.Enqueue(to);

    public IEmailService CreateProxy()
    {
        var proxy = DispatchProxy.Create<IEmailService, ContactEmailProxy>();
        ((ContactEmailProxy)(object)proxy).Owner = this;
        return proxy;
    }
}

public class ContactEmailProxy : DispatchProxy
{
    internal ContactEmailRecorder Owner = null!;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(IEmailService.SendEmailAsync))
        {
            Owner.Record((string)args![0]!);
            return Task.FromResult(Owner.Result);
        }
        return Task.FromResult(true);
    }
}
