using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Subscriptions.Dtos;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Subscriptions;

/// <summary>Webhook thanh toán chống xử lý lặp theo từng OrderId (kiểm thử lại BUG-SUB-01).</summary>
[Collection(IntegrationTestCollection.Name)]
public class SubscriptionsControllerIntegrationTests : IAsyncLifetime
{
    // Cùng giá trị HrApiFactory cấu hình cho Payment:WebhookSecret
    private const string WebhookSecret = "integration-tests-payment-webhook-secret-0123456789";

    private readonly HrApiFactory _factory;

    public SubscriptionsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static async Task<CheckoutResultDto> CheckoutAsync(HttpClient client, int months = 1)
    {
        var response = await client.PostAsJsonAsync("/api/v1/subscriptions/checkout", new { plan = "PRO", months });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<CheckoutResultDto>>())!.Data!;
    }

    private async Task PayAsync(CheckoutResultDto order)
    {
        using var gateway = _factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/subscriptions/webhook")
        {
            Content = JsonContent.Create(new { orderId = order.OrderId, amount = order.AmountVnd, status = "PAID" })
        };
        request.Headers.Add("X-Webhook-Secret", WebhookSecret);

        var response = await gateway.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // SUB-IT-022
    [Fact]
    public async Task PostWebhook_DonCuThanhToanSauDonMoi_VanGiaHan()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Pay Corp", verified: true);
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 10, employerId: 100, companyId: 100);
        });
        var employer = await _factory.CreateClientForUserAsync(10);

        var orderA = await CheckoutAsync(employer);
        var orderB = await CheckoutAsync(employer);
        orderA.OrderId.Should().NotBe(orderB.OrderId);

        // Đơn mới (B) thanh toán trước, đơn cũ (A) thanh toán sau: cả hai đều được cộng tháng
        await PayAsync(orderB);
        await PayAsync(orderA);
        // Cổng thanh toán gửi lại webhook của A: không cộng thêm lần nữa
        await PayAsync(orderA);

        await _factory.WithDbAsync(async db =>
        {
            (await db.PaymentTransactions.CountAsync(t => t.CompanyId == 100)).Should().Be(2);
            var sub = await db.CompanySubscriptions.AsNoTracking().SingleAsync(s => s.CompanyId == 100);
            sub.EndDate.Should().BeCloseTo(DateTime.Now.AddMonths(2), TimeSpan.FromDays(1));
        });
    }

    // SUB-IT-007 [BUG-SUB-02]
    [Fact]
    public async Task GetCurrent_CongTyDaAn_KhongTaoThemGoi()
    {
        await _factory.WithDbAsync(async db =>
        {
            var company = await TestDatabaseHelper.CreateCompanyAsync(db, 77, "Công ty đã ẩn");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 77, employerId: 77, companyId: 77);
            db.CompanySubscriptions.Add(new HR.Domain.Entities.CompanySubscription
            {
                CompanyId = 77, PlanName = HR.Domain.Enums.SubscriptionPlan.PRO,
                StartDate = DateTime.Today.AddMonths(-1), EndDate = DateTime.Today.AddMonths(1)
            });
            company.DeletedAt = DateTime.Now;
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(77);

        for (var i = 0; i < 3; i++)
            (await client.GetAsync("/api/v1/subscriptions/current")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await _factory.WithDbAsync(db => db.CompanySubscriptions.IgnoreQueryFilters().CountAsync(s => s.CompanyId == 77)))
            .Should().Be(1);
    }

    // ===================== Hỗ trợ chung =====================

    private const string WebhookUrl = "/api/v1/subscriptions/webhook";

    private static string Sign(string orderId, decimal amount, string status, string secret = WebhookSecret)
    {
        using var hmac = new System.Security.Cryptography.HMACSHA256(System.Text.Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(System.Text.Encoding.UTF8.GetBytes($"{orderId}|{amount:0}|{status}"))).ToLowerInvariant();
    }

    private static object Payload(string orderId, decimal amount, string status = "PAID", string? signature = null) =>
        new { orderId, amount, status, signature = signature ?? Sign(orderId, amount, status) };

    private Task SeedEmployerAsync(int companyId = 30, int userId = 30) => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateCompanyAsync(db, companyId, $"Công ty {companyId}", verified: true);
        await TestDatabaseHelper.CreateEmployerAsync(db, userId: userId, employerId: userId, companyId: companyId);
    });

    /// <summary>NTD chưa liên kết công ty (employers.company_id = null).</summary>
    private Task SeedEmployerWithoutCompanyAsync(int userId) => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateUserAsync(db, userId, $"employer{userId}@example.com", TestRoles.Employer);
        db.Employers.Add(new HR.Domain.Entities.Employer { Id = userId, UserId = userId, CompanyId = null, Position = "HR" });
        await db.SaveChangesAsync();
    });

    private static async Task<System.Text.Json.JsonElement> JsonAsync(HttpResponseMessage response) =>
        System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static async Task ShouldFailAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be(code);
    }

    private Task<HR.Domain.Entities.CompanySubscription?> SubscriptionOfAsync(int companyId) =>
        _factory.WithDbAsync(db => db.CompanySubscriptions.AsNoTracking().SingleOrDefaultAsync(s => s.CompanyId == companyId));

    /// <summary>Host con (cùng container MySQL) với cấu hình/dịch vụ thay thế; dọn DB sau khi host khởi động.</summary>
    private async Task<Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>> CreateHostAsync(
        Action<Microsoft.AspNetCore.Hosting.IWebHostBuilder> configure)
    {
        var host = _factory.WithWebHostBuilder(configure);
        host.CreateClient().Dispose(); // khởi động host (Program.cs chạy migrate + DataSeeder)
        await _factory.ResetDatabaseAsync();
        return host;
    }

    private Task<Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>> CreateHostWithFakeEmailAsync(
        HR.IntegrationTests.Authentication.RecordingEmailService emails) =>
        CreateHostAsync(b => Microsoft.AspNetCore.TestHost.WebHostBuilderExtensions.ConfigureTestServices(b, services =>
        {
            Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions
                .RemoveAll<HR.Application.Common.Interfaces.IEmailService>(services);
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services, emails.CreateProxy());
        }));

    // ===================== GET /plans =====================

    // SUB-IT-002
    [Fact]
    public async Task GetPlans_Khach_Tra4GoiDungGia()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/subscriptions/plans");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await JsonAsync(response)).GetProperty("data");
        data.GetArrayLength().Should().Be(4);
        var pro = data.EnumerateArray().Single(p => p.GetProperty("plan").GetString() == "PRO");
        pro.GetProperty("plan").ValueKind.Should().Be(System.Text.Json.JsonValueKind.String);
        pro.GetProperty("monthlyPriceVnd").GetDecimal().Should().Be(1_990_000);
    }

    // ===================== GET /current =====================

    // SUB-IT-003
    [Fact]
    public async Task GetCurrent_NtdChuaCoGoi_Tra200VaTaoGoiFree()
    {
        await SeedEmployerAsync();
        var client = await _factory.CreateClientForUserAsync(30);

        var response = await client.GetAsync("/api/v1/subscriptions/current");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await JsonAsync(response)).GetProperty("data");
        data.GetProperty("planName").GetString().Should().Be("FREE");
        data.GetProperty("maxJobs").GetInt32().Should().Be(3);
        (await _factory.WithDbAsync(db => db.CompanySubscriptions.CountAsync(s => s.CompanyId == 30))).Should().Be(1);
    }

    // SUB-IT-004
    [Fact]
    public async Task GetCurrent_ChuaDangNhap_Tra401()
    {
        (await _factory.CreateAnonymousClient().GetAsync("/api/v1/subscriptions/current"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // SUB-IT-005
    [Fact]
    public async Task GetCurrent_UngVien_Tra403()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCandidateAsync(db, 40));
        var client = await _factory.CreateClientForUserAsync(40);

        (await client.GetAsync("/api/v1/subscriptions/current")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // SUB-IT-006
    [Fact]
    public async Task GetCurrent_NtdChuaLienKetCongTy_Tra400()
    {
        await SeedEmployerWithoutCompanyAsync(50);
        var client = await _factory.CreateClientForUserAsync(50);

        await ShouldFailAsync(await client.GetAsync("/api/v1/subscriptions/current"), HttpStatusCode.BadRequest, "COMPANY_REQUIRED");
    }

    // ===================== POST /checkout =====================

    // SUB-IT-008
    [Fact]
    public async Task PostCheckout_Pro12Thang_Tra200GiamGia()
    {
        await SeedEmployerAsync();
        var client = await _factory.CreateClientForUserAsync(30);

        var response = await client.PostAsJsonAsync("/api/v1/subscriptions/checkout", new { plan = "PRO", months = 12 });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var raw = await response.Content.ReadAsStringAsync();
        var data = System.Text.Json.JsonDocument.Parse(raw).RootElement.GetProperty("data");
        data.GetProperty("amountVnd").GetDecimal().Should().Be(19_104_000);
        data.GetProperty("months").GetInt32().Should().Be(12);
        data.GetProperty("orderId").GetString().Should().MatchRegex(@"HR_SUB_30_\d+_PRO");
        raw.Should().NotContainEquivalentOf("signature");
        raw.Should().NotContain(WebhookSecret);
    }

    // SUB-IT-009
    [Fact]
    public async Task PostCheckout_GoiFree_Tra400()
    {
        await SeedEmployerAsync();
        var client = await _factory.CreateClientForUserAsync(30);

        await ShouldFailAsync(await client.PostAsJsonAsync("/api/v1/subscriptions/checkout", new { plan = "FREE", months = 1 }),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    // SUB-IT-010 [BUG-SUB-03]
    [Fact]
    public async Task PostCheckout_SoThang30_Tra400()
    {
        await SeedEmployerAsync();
        var client = await _factory.CreateClientForUserAsync(30);

        var response = await client.PostAsJsonAsync("/api/v1/subscriptions/checkout", new { plan = "PRO", months = 30 });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!;
        error.Code.Should().Be("VALIDATION_FAILED");
        error.Details.Should().Contain(d => d.Field.EndsWith("Months", StringComparison.OrdinalIgnoreCase));
    }

    // SUB-IT-011
    [Fact]
    public async Task PostCheckout_NtdChuaLienKetCongTy_Tra400()
    {
        await SeedEmployerWithoutCompanyAsync(50);
        var client = await _factory.CreateClientForUserAsync(50);

        await ShouldFailAsync(await client.PostAsJsonAsync("/api/v1/subscriptions/checkout", new { plan = "PRO", months = 1 }),
            HttpStatusCode.BadRequest, "COMPANY_REQUIRED");
    }

    // SUB-IT-012
    [Fact]
    public async Task PostCheckout_ChuaDangNhap_Tra401()
    {
        (await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/subscriptions/checkout", new { plan = "PRO", months = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // SUB-IT-013
    [Fact]
    public async Task PostCheckout_UngVien_Tra403()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCandidateAsync(db, 40));
        var client = await _factory.CreateClientForUserAsync(40);

        (await client.PostAsJsonAsync("/api/v1/subscriptions/checkout", new { plan = "PRO", months = 1 }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ===================== POST /webhook =====================

    // SUB-IT-014
    [Fact]
    public async Task PostWebhook_ChuKyHopLe_Tra200VaKichHoat()
    {
        var emails = new HR.IntegrationTests.Authentication.RecordingEmailService();
        await using var host = await CreateHostWithFakeEmailAsync(emails);
        await SeedEmployerAsync();
        var employer = host.CreateClient();
        (await _factory.GetIdentityAsync(30)).ApplyTo(employer.DefaultRequestHeaders);
        var order = await CheckoutAsync(employer, 12);

        var response = await host.CreateClient().PostAsJsonAsync(WebhookUrl, Payload(order.OrderId, order.AmountVnd));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await JsonAsync(response)).GetProperty("success").GetBoolean().Should().BeTrue();
        var sub = (await SubscriptionOfAsync(30))!;
        sub.PlanName.Should().Be(HR.Domain.Enums.SubscriptionPlan.PRO);
        sub.EndDate.Date.Should().Be(DateTime.Today.AddMonths(12));
        sub.LastPaymentOrderId.Should().Be(order.OrderId);
        emails.Sent.Should().ContainSingle(m => m.To == "employer30@example.com");
    }

    // SUB-IT-015
    [Fact]
    public async Task PostWebhook_HeaderSecretHopLe_Tra200()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCompanyAsync(db, 30, "Công ty 30"));
        using var request = new HttpRequestMessage(HttpMethod.Post, WebhookUrl)
        {
            Content = JsonContent.Create(new { orderId = "HR_SUB_30_1700000000_PRO_abcd1234", amount = 1_990_000m, status = "PAID" })
        };
        request.Headers.Add("X-Webhook-Secret", WebhookSecret);

        var response = await _factory.CreateAnonymousClient().SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await JsonAsync(response)).GetProperty("success").GetBoolean().Should().BeTrue();
        (await SubscriptionOfAsync(30))!.PlanName.Should().Be(HR.Domain.Enums.SubscriptionPlan.PRO);
    }

    // SUB-IT-016
    [Fact]
    public async Task PostWebhook_SaiChuKy_Tra401()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCompanyAsync(db, 30, "Công ty 30"));

        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync(WebhookUrl,
            Payload("HR_SUB_30_1700000000_PRO_abcd1234", 1_990_000m, signature: Guid.NewGuid().ToString("N")));

        await ShouldFailAsync(response, HttpStatusCode.Unauthorized, "INVALID_WEBHOOK_SIGNATURE");
        (await SubscriptionOfAsync(30)).Should().BeNull();
        (await _factory.WithDbAsync(db => db.PaymentTransactions.CountAsync())).Should().Be(0);
    }

    // SUB-IT-017
    [Fact]
    public async Task PostWebhook_SoTienKhongKhop_Tra400()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCompanyAsync(db, 30, "Công ty 30"));

        await ShouldFailAsync(await _factory.CreateAnonymousClient().PostAsJsonAsync(WebhookUrl,
                Payload("HR_SUB_30_1700000000_PRO_abcd1234", 1000m)),
            HttpStatusCode.BadRequest, "INVALID_PAYMENT_AMOUNT");
    }

    // SUB-IT-018
    [Fact]
    public async Task PostWebhook_MaDonSai_Tra400()
    {
        await ShouldFailAsync(await _factory.CreateAnonymousClient().PostAsJsonAsync(WebhookUrl, Payload("ABC", 1_990_000m)),
            HttpStatusCode.BadRequest, "INVALID_ORDER_ID");
    }

    // SUB-IT-019
    [Fact]
    public async Task PostWebhook_CongTyKhongTonTai_Tra404()
    {
        await ShouldFailAsync(await _factory.CreateAnonymousClient().PostAsJsonAsync(WebhookUrl,
                Payload("HR_SUB_99999_1700000000_PRO_abcd1234", 1_990_000m)),
            HttpStatusCode.NotFound, "COMPANY_NOT_FOUND");
    }

    // SUB-IT-020
    [Fact]
    public async Task PostWebhook_TrangThaiFailed_Tra200SuccessFalse()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCompanyAsync(db, 30, "Công ty 30"));

        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync(WebhookUrl,
            Payload("HR_SUB_30_1700000000_PRO_abcd1234", 1_990_000m, status: "FAILED"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await JsonAsync(response)).GetProperty("success").GetBoolean().Should().BeFalse();
        (await SubscriptionOfAsync(30)).Should().BeNull();
        (await _factory.WithDbAsync(db => db.PaymentTransactions.CountAsync())).Should().Be(0);
    }

    // SUB-IT-021
    [Fact]
    public async Task PostWebhook_GuiLaiCungMaDon_KhongGiaHanLanHai()
    {
        var emails = new HR.IntegrationTests.Authentication.RecordingEmailService();
        await using var host = await CreateHostWithFakeEmailAsync(emails);
        await SeedEmployerAsync();
        var employer = host.CreateClient();
        (await _factory.GetIdentityAsync(30)).ApplyTo(employer.DefaultRequestHeaders);
        var order = await CheckoutAsync(employer, 12);
        var gateway = host.CreateClient();

        (await gateway.PostAsJsonAsync(WebhookUrl, Payload(order.OrderId, order.AmountVnd))).StatusCode.Should().Be(HttpStatusCode.OK);
        var endAfterFirst = (await SubscriptionOfAsync(30))!.EndDate;

        var second = await gateway.PostAsJsonAsync(WebhookUrl, Payload(order.OrderId, order.AmountVnd));

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await JsonAsync(second)).GetProperty("success").GetBoolean().Should().BeTrue();
        (await SubscriptionOfAsync(30))!.EndDate.Should().Be(endAfterFirst);
        emails.Sent.Should().HaveCount(1);
    }

    // SUB-IT-023
    [Fact]
    public async Task PostWebhook_ChuaCauHinhSecret_TuChoiVaKhongKichHoat()
    {
        await using var host = await CreateHostAsync(b =>
        {
            b.UseSetting("Payment:WebhookSecret", "");
            b.UseSetting("PAYMENT_WEBHOOK_SECRET", "");
        });
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCompanyAsync(db, 30, "Công ty 30"));
        const string orderId = "HR_SUB_30_1700000000_PRO_abcd1234";
        // Chữ ký tính bằng secret rỗng: nếu hệ thống không fail-closed thì ai cũng tự tạo được chữ ký này
        var payload = Payload(orderId, 1_990_000m, signature: Sign(orderId, 1_990_000m, "PAID", secret: ""));

        var response = await host.CreateClient().PostAsJsonAsync(WebhookUrl, payload);

        ((int)response.StatusCode).Should().BeGreaterThanOrEqualTo(500);
        var error = (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!;
        error.Code.Should().Be("SERVER_ERROR");
        error.Message.Should().NotContain("WebhookSecret");
        (await SubscriptionOfAsync(30)).Should().BeNull();
        (await _factory.WithDbAsync(db => db.PaymentTransactions.CountAsync())).Should().Be(0);
    }
}
