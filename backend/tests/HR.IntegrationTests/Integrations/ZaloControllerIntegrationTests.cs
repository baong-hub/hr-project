using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.IntegrationTests.Common;
using Xunit;

namespace HR.IntegrationTests.Integrations;

/// <summary>/api/v1/zalo/* (permission system:config) — Zalo ở chế độ giả lập, không gọi Zalo thật.</summary>
[Collection(IntegrationTestCollection.Name)]
public class ZaloControllerIntegrationTests : IAsyncLifetime
{
    private const int AdminUserId = 1, EmployerUserId = 10;

    private readonly HrApiFactory _factory;

    public ZaloControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, AdminUserId, "admin@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Zalo Corp");
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, 100, 100);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // INTG-IT-024
    [Fact]
    public async Task GetStatus_Admin_Tra200()
    {
        var client = await _factory.CreateClientForUserAsync(AdminUserId);

        var response = await client.GetAsync("/api/v1/zalo/status");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        data.GetProperty("isSimulationMode").GetBoolean().Should().BeTrue();
        data.GetProperty("availableTemplates").EnumerateArray()
            .Select(t => t.GetProperty("templateId").GetString())
            .Should().BeEquivalentTo("ZNS_INTERVIEW_INVITE_V1", "ZNS_OFFER_ISSUED_V1", "ZNS_APPLICATION_STATUS_V1");
    }

    // INTG-IT-025
    [Fact]
    public async Task GetStatus_NhaTuyenDung_Tra403()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await client.GetAsync("/api/v1/zalo/status");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // INTG-IT-026
    [Fact]
    public async Task GetStatus_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/zalo/status");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // INTG-IT-027
    [Fact]
    public async Task TestSend_Admin_GiaLapThanhCong()
    {
        var client = await _factory.CreateClientForUserAsync(AdminUserId);

        var response = await client.PostAsJsonAsync("/api/v1/zalo/test-send", new { phoneNumber = "0912345678" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        data.GetProperty("success").GetBoolean().Should().BeTrue();
        data.GetProperty("mode").GetString().Should().Be("SIMULATION");
        data.GetProperty("templateId").GetString().Should().Be("ZNS_INTERVIEW_INVITE_V1");
        data.GetProperty("recipientPhone").GetString().Should().Be("84912345678");
        data.GetProperty("messageId").GetString().Should().StartWith("ZNS_SIM_");
    }

    // INTG-IT-028
    [Fact]
    public async Task TestSend_SoDienThoaiRong_Tra400()
    {
        var client = await _factory.CreateClientForUserAsync(AdminUserId);

        var response = await client.PostAsJsonAsync("/api/v1/zalo/test-send", new { phoneNumber = "  " });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("VALIDATION_FAILED");
    }

    // INTG-IT-029
    [Fact]
    public async Task TestSend_NhaTuyenDung_Tra403()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await client.PostAsJsonAsync("/api/v1/zalo/test-send", new { phoneNumber = "0912345678" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
