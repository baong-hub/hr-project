using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.Login;
using HR.IntegrationTests.Common;
using Xunit;

namespace HR.IntegrationTests.ApiSecurity;

/// <summary>Security testing cơ bản cho API: rate limiting (429), Swagger/OpenAPI có khai báo JWT Bearer, hợp đồng JSON.</summary>
[Collection(IntegrationTestCollection.Name)]
public class ApiSecurityIntegrationTests(HrApiFactory factory)
{
    [Fact]
    public async Task Login_GuiLienTiepVuotNguong_TraVe429TooManyRequests()
    {
        // Arrange: IP riêng (X-Forwarded-For) để không ảnh hưởng hạn mức của các test đăng nhập khác
        using var client = factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.42");
        var statuses = new List<HttpStatusCode>();

        // Act: AuthLimiter cho phép 20 request/phút/IP
        for (var i = 0; i < 25; i++)
        {
            var response = await client.PostAsJsonAsync("/api/v1/auth/login",
                new LoginCommand("rate_limit@example.com", "WrongPassword123"));
            statuses.Add(response.StatusCode);
        }

        // Assert
        statuses[0].Should().NotBe(HttpStatusCode.TooManyRequests);
        statuses.Should().Contain(HttpStatusCode.TooManyRequests);
        statuses.GetRange(0, 20).Should().NotContain(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task SwaggerJson_MoiTruongDevelopment_CoKhaiBaoBearerJwt()
    {
        // Arrange
        using var client = factory.CreateAnonymousClient();

        // Act
        var response = await client.GetAsync("/swagger/v1/swagger.json");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var doc = await response.Content.ReadFromJsonAsync<JsonElement>();
        doc.GetProperty("info").GetProperty("title").GetString().Should().Be("HR Portal API");
        var bearer = doc.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        bearer.GetProperty("type").GetString().Should().Be("http");
        bearer.GetProperty("scheme").GetString().Should().Be("bearer");
        doc.GetProperty("paths").TryGetProperty("/api/v1/auth/login", out _).Should().BeTrue();
    }

    [Fact]
    public async Task GetJobs_KhachVangLai_TraVeJsonDungCauTrucApiResponse()
    {
        // Arrange
        using var client = factory.CreateAnonymousClient();

        // Act
        var response = await client.GetAsync("/api/v1/jobs?page=1&pageSize=5");

        // Assert: kiểm tra cả Content-Type và cấu trúc response, không chỉ status code
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("success").GetBoolean().Should().BeTrue();
        json.GetProperty("data").TryGetProperty("items", out var items).Should().BeTrue();
        items.ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public async Task Login_ThieuTruongBatBuoc_TraVe400()
    {
        // Arrange
        using var client = factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.43");

        // Act
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "", password = "" });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
