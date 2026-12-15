using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Jobs.Commands.CreateJob;
using HR.Application.Subscriptions.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Subscriptions;

/// <summary>
/// Luồng nâng cấp gói end-to-end qua HTTP với MySQL thật:
/// NTD tạo đơn (checkout) → khách chuyển khoản → cổng thanh toán gọi webhook (ký HMAC) → hệ thống tự kích hoạt gói mới
/// → hạn mức mới có hiệu lực ngay (đăng thêm tin vượt hạn mức FREE).
/// Không có tiền thật: webhook được giả lập bằng secret của môi trường test.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class SubscriptionUpgradeFlowIntegrationTests : IAsyncLifetime
{
    // Trùng với secret HrApiFactory cấu hình cho môi trường test
    private const string WebhookSecret = "integration-tests-payment-webhook-secret-0123456789";
    private const int CompanyId = 500;
    private const int EmployerUserId = 50;
    private const int EmployerId = 500;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly HrApiFactory _factory;

    public SubscriptionUpgradeFlowIntegrationTests(HrApiFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, CompanyId, "Upgrade Corp", verified: true);
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, EmployerId, CompanyId);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ---------- helpers ----------

    private static string Sign(string orderId, decimal amount, string status)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(WebhookSecret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{orderId}|{amount:0}|{status}"))).ToLowerInvariant();
    }

    /// <summary>Cổng thanh toán gọi webhook (không đăng nhập, có chữ ký HMAC).</summary>
    private Task<HttpResponseMessage> GatewayCallsWebhookAsync(string orderId, decimal amount, string status = "PAID", string? signature = null) =>
        _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/subscriptions/webhook", new PaymentWebhookRequest
        {
            OrderId = orderId,
            Amount = amount,
            Status = status,
            Signature = signature ?? Sign(orderId, amount, status),
        });

    private static async Task<CheckoutResultDto> CheckoutAsync(HttpClient client, SubscriptionPlan plan, int months)
    {
        var response = await client.PostAsJsonAsync("/api/v1/subscriptions/checkout", new { plan = plan.ToString(), months });
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApiResponse<CheckoutResultDto>>(Json))!.Data!;
    }

    private static async Task<CompanySubscriptionStatusDto> CurrentAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/subscriptions/current");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApiResponse<CompanySubscriptionStatusDto>>(Json))!.Data!;
    }

    private static CreateJobCommand NewJob(int i) => new(
        Title: $"Upgrade flow job {i}",
        Description: "Integration test description field with at least fifty characters long.",
        Requirements: "Integration test requirements field with at least fifty characters long.",
        Benefits: "Lunch",
        SalaryFrom: 10000000,
        SalaryTo: 20000000,
        City: "Hà Nội",
        ExpiredAt: DateTime.Today.AddDays(30));

    private Task SeedOpenJobsAsync(int count) => _factory.WithDbAsync(async db =>
    {
        for (var i = 1; i <= count; i++)
            db.Jobs.Add(TestDatabaseHelper.NewJob(5000 + i, CompanyId, EmployerId, $"Open job {i}"));
        await db.SaveChangesAsync();
    });

    private Task<CompanySubscription?> SubscriptionInDbAsync() =>
        _factory.WithDbAsync(db => db.CompanySubscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == CompanyId));

    private Task SetSubscriptionAsync(SubscriptionPlan plan, DateTime endDate, string? lastOrderId = null) => _factory.WithDbAsync(async db =>
    {
        var limits = HR.Domain.Rules.SubscriptionPlanCatalog.Get(plan);
        db.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = CompanyId,
            PlanName = plan,
            MaxJobs = limits.MaxJobs,
            MaxCvViews = limits.MaxCvViews,
            MaxRecruiters = limits.MaxRecruiters,
            AiScreening = limits.AiScreening,
            StartDate = DateTime.Today.AddMonths(-1),
            EndDate = endDate,
            LastPaymentOrderId = lastOrderId,
        });
        await db.SaveChangesAsync();
    });

    // ---------- happy path ----------

    [Fact]
    public async Task FreeToPro_PayThenWebhook_ShouldActivateProAndUnlockHigherJobLimit()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);
        await SeedOpenJobsAsync(3); // đã dùng hết hạn mức FREE (3 tin)

        // Trước khi mua: đăng tin thứ 4 bị chặn
        var blocked = await client.PostAsJsonAsync("/api/v1/jobs", NewJob(4));
        blocked.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await blocked.Content.ReadFromJsonAsync<ApiResponse<object>>(Json))!.Error!.Message.Should().Contain("Gói FREE");

        // 1. Khách chọn gói PRO 1 tháng → hệ thống sinh đơn + QR đúng số tiền
        var checkout = await CheckoutAsync(client, SubscriptionPlan.PRO, months: 1);
        checkout.AmountVnd.Should().Be(1_990_000);
        checkout.OrderId.Should().StartWith($"HR_SUB_{CompanyId}_").And.EndWith("_PRO");
        checkout.QrCodeUrl.Should().Contain("amount=1990000").And.Contain(Uri.EscapeDataString(checkout.OrderId));

        // 2. Khách chuyển khoản, 3. cổng thanh toán báo thành công qua webhook
        var webhook = await GatewayCallsWebhookAsync(checkout.OrderId, checkout.AmountVnd);
        webhook.StatusCode.Should().Be(HttpStatusCode.OK);
        (await webhook.Content.ReadAsStringAsync()).Should().Contain("\"success\":true");

        // 4. Gói mới tự động vào tài khoản người mua
        var current = await CurrentAsync(client);
        current.PlanName.Should().Be(SubscriptionPlan.PRO);
        current.MaxJobs.Should().Be(15);
        current.AiScreening.Should().BeTrue();
        current.IsActive.Should().BeTrue();

        var sub = await SubscriptionInDbAsync();
        sub!.LastPaymentOrderId.Should().Be(checkout.OrderId);
        sub.EndDate.Date.Should().Be(DateTime.Now.AddMonths(1).Date);

        // 5. Hạn mức mới có hiệu lực ngay: đăng được tin thứ 4
        var allowed = await client.PostAsJsonAsync("/api/v1/jobs", NewJob(4));
        allowed.StatusCode.Should().Be(HttpStatusCode.Created, await allowed.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ProToBusiness_Upgrade_ShouldSwitchPlanAndLimits()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);
        await SetSubscriptionAsync(SubscriptionPlan.PRO, DateTime.Today.AddDays(10), lastOrderId: "HR_SUB_500_1000_PRO");

        var checkout = await CheckoutAsync(client, SubscriptionPlan.BUSINESS, months: 1);
        checkout.AmountVnd.Should().Be(4_990_000);

        (await GatewayCallsWebhookAsync(checkout.OrderId, checkout.AmountVnd)).StatusCode.Should().Be(HttpStatusCode.OK);

        var current = await CurrentAsync(client);
        current.PlanName.Should().Be(SubscriptionPlan.BUSINESS);
        current.MaxJobs.Should().Be(50);
        current.MaxCvViews.Should().Be(500);
    }

    [Fact]
    public async Task YearlyCheckout_ShouldChargeDiscountedPriceAndGrant12Months()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);

        var checkout = await CheckoutAsync(client, SubscriptionPlan.ENTERPRISE, months: 12);
        checkout.AmountVnd.Should().Be(95_904_000); // 9.990.000 x 12 x 0.8

        (await GatewayCallsWebhookAsync(checkout.OrderId, checkout.AmountVnd)).StatusCode.Should().Be(HttpStatusCode.OK);

        var sub = await SubscriptionInDbAsync();
        sub!.PlanName.Should().Be(SubscriptionPlan.ENTERPRISE);
        sub.EndDate.Date.Should().Be(DateTime.Now.AddMonths(12).Date);
    }

    // ---------- the FREE placeholder must not be carried over ----------

    [Fact]
    public async Task FreeToPro_AfterViewingCurrentPlan_ShouldGrantOnlyPaidMonths()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);

        // NTD mở trang "Gói hiện tại" trước khi mua → hệ thống tự tạo gói FREE (hạn 1 năm)
        (await CurrentAsync(client)).PlanName.Should().Be(SubscriptionPlan.FREE);

        var checkout = await CheckoutAsync(client, SubscriptionPlan.PRO, months: 1);
        (await GatewayCallsWebhookAsync(checkout.OrderId, checkout.AmountVnd)).StatusCode.Should().Be(HttpStatusCode.OK);

        // Trả tiền 1 tháng PRO thì chỉ được 1 tháng PRO, không cộng dồn thời hạn của gói FREE
        var sub = await SubscriptionInDbAsync();
        sub!.PlanName.Should().Be(SubscriptionPlan.PRO);
        sub.EndDate.Date.Should().Be(DateTime.Now.AddMonths(1).Date);
    }

    // ---------- the gateway's retries and out-of-order payments ----------

    [Fact]
    public async Task WebhookRetriedByGateway_ShouldNotGrantExtraMonths()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);
        var checkout = await CheckoutAsync(client, SubscriptionPlan.PRO, months: 1);

        await GatewayCallsWebhookAsync(checkout.OrderId, checkout.AmountVnd);
        var endAfterFirst = (await SubscriptionInDbAsync())!.EndDate;
        var retry = await GatewayCallsWebhookAsync(checkout.OrderId, checkout.AmountVnd);

        retry.StatusCode.Should().Be(HttpStatusCode.OK);
        (await SubscriptionInDbAsync())!.EndDate.Should().Be(endAfterFirst);
    }

    [Fact]
    public async Task TwoOrders_PaidInReverseOrder_ShouldCreditBothPayments()
    {
        // Khách tạo đơn A (PRO), đổi ý tạo đơn B (BUSINESS) và trả B trước, sau đó trả nốt A.
        // Cả hai lần đều là tiền thật đã nhận, nên phải được cộng tháng (không được nuốt tiền đơn A).
        var orderA = $"HR_SUB_{CompanyId}_{DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 60}_PRO";
        var orderB = $"HR_SUB_{CompanyId}_{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}_BUSINESS";

        (await GatewayCallsWebhookAsync(orderB, 4_990_000)).StatusCode.Should().Be(HttpStatusCode.OK);
        var endAfterB = (await SubscriptionInDbAsync())!.EndDate;

        (await GatewayCallsWebhookAsync(orderA, 1_990_000)).StatusCode.Should().Be(HttpStatusCode.OK);

        var sub = await SubscriptionInDbAsync();
        sub!.EndDate.Should().BeAfter(endAfterB, "đơn A đã thanh toán thì phải được ghi nhận");
    }

    // ---------- payment did not go through / forged calls ----------

    [Fact]
    public async Task ForgedWebhook_WithoutValidSignature_ShouldBeRejectedAndKeepFreePlan()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);
        var checkout = await CheckoutAsync(client, SubscriptionPlan.ENTERPRISE, months: 1);

        var forged = await GatewayCallsWebhookAsync(checkout.OrderId, checkout.AmountVnd, signature: "deadbeef");

        forged.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SubscriptionInDbAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Underpaid_ShouldBeRejectedAndKeepFreePlan()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);
        var checkout = await CheckoutAsync(client, SubscriptionPlan.BUSINESS, months: 1);

        var response = await GatewayCallsWebhookAsync(checkout.OrderId, 1_000_000);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await SubscriptionInDbAsync()).Should().BeNull();
    }

    [Theory]
    [InlineData("FAILED")]
    [InlineData("CANCELLED")]
    public async Task FailedOrCancelledPayment_ShouldNotActivatePlan(string status)
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);
        var checkout = await CheckoutAsync(client, SubscriptionPlan.PRO, months: 1);

        var response = await GatewayCallsWebhookAsync(checkout.OrderId, checkout.AmountVnd, status);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("\"success\":false");
        (await SubscriptionInDbAsync()).Should().BeNull();
    }

    [Fact]
    public async Task Checkout_WithMoreThan24Months_ShouldBeRejectedInsteadOfSilentlyCutTo24()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await client.PostAsJsonAsync("/api/v1/subscriptions/checkout", new { plan = "PRO", months = 30 });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
