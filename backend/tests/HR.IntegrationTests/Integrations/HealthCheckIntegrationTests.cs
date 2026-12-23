using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using FluentAssertions;
using HR.API.Services;
using HR.Infrastructure.Persistence;
using HR.IntegrationTests.Common;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Xunit;

namespace HR.IntegrationTests.Integrations;

/// <summary>/health (liveness) và /health/ready (readiness, kiểm tra MySQL).</summary>
[Collection(IntegrationTestCollection.Name)]
public class HealthCheckIntegrationTests
{
    private readonly HrApiFactory _factory;

    public HealthCheckIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    // INTG-IT-030
    [Fact]
    public async Task Health_Liveness_Tra200()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("Healthy");
    }

    // INTG-IT-031
    [Fact]
    public async Task Health_Ready_CoDb_Tra200()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/health/ready");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("Healthy");
    }

    // INTG-IT-032
    // Không dừng container MySQL dùng chung của HrApiFactory (các lớp test khác trong collection cần nó).
    // Thay vào đó: host phụ (WithWebHostBuilder, cùng container để khởi động/migrate được) mà check "database"
    // dùng DatabaseHealthCheck thật trỏ tới một MySQL không tồn tại — tương đương "mất DB" với readiness.
    [Fact]
    public async Task Health_Ready_MatDb_Tra503()
    {
        const string unreachable = "Server=127.0.0.1;Port=1;Database=hr_missing;User=x;Password=x;Connection Timeout=2";
        using var lostDbFactory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.Configure<HealthCheckServiceOptions>(options =>
            {
                var original = options.Registrations.Single(r => r.Name == "database");
                options.Registrations.Remove(original);
                options.Registrations.Add(new HealthCheckRegistration(
                    "database",
                    _ => new DatabaseHealthCheck(new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
                        .UseMySql(unreachable, new MySqlServerVersion(new Version(8, 0, 31)))
                        .Options)),
                    HealthStatus.Unhealthy,
                    original.Tags));
            });
        }));
        var client = lostDbFactory.CreateClient();

        var ready = await client.GetAsync("/health/ready");
        var live = await client.GetAsync("/health");

        ready.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await ready.Content.ReadAsStringAsync()).Should().Be("Unhealthy");
        live.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
