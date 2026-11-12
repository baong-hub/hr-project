using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Reports.Dtos;
using HR.Domain.Entities;
using HR.IntegrationTests.Common;
using Xunit;

namespace HR.IntegrationTests.Reports;

[Collection(IntegrationTestCollection.Name)]
public class ReportsControllerIntegrationTests : IAsyncLifetime
{
    private const int EmployerUserId = 1;

    private readonly HrApiFactory _factory;
    private HttpClient _client = null!;

    public ReportsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Report Corp");
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, employerId: 10, companyId: 100);
            db.Jobs.Add(TestDatabaseHelper.NewJob(1, companyId: 100, employerId: 10, "Integration Job", expiredAt: DateTime.Today.AddDays(30)));
            await db.SaveChangesAsync();
        });
        _client = await _factory.CreateClientForUserAsync(EmployerUserId);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GetEmployerSummary_WithoutDateRange_ShouldReturnDefault30DaysData()
    {
        // Arrange
        await _factory.WithDbAsync(async db =>
        {
            db.JobViewLogs.Add(new JobViewLog { Id = 1, JobId = 1, IpAddress = "127.0.0.1", ViewedAt = DateTime.Today.AddDays(-5) });
            // Outside the default 30-day window: must not be counted.
            db.JobViewLogs.Add(new JobViewLog { Id = 2, JobId = 1, IpAddress = "127.0.0.2", ViewedAt = DateTime.Today.AddDays(-45) });
            await db.SaveChangesAsync();
        });

        // Act
        var response = await _client.GetAsync("/api/v1/reports/employer/summary");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<EmployerSummaryDto>>();
        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();
        result.Data.Should().NotBeNull();
        result.Data!.TotalViews.Should().Be(1);
    }

    [Fact]
    public async Task GetEmployerSummary_WhenSuccessful_ShouldReturn200OK()
    {
        // Act
        var response = await _client.GetAsync("/api/v1/reports/employer/summary?from=2026-08-01&to=2026-08-31");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<EmployerSummaryDto>>();
        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();
    }

    [Fact]
    public async Task GetEmployerSummary_WhenCandidate_ShouldReturn403Forbidden()
    {
        // Arrange: candidates do not hold "report:view" (reports:view).
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCandidateAsync(db, 2));
        var client = await _factory.CreateClientForUserAsync(2);

        // Act
        var response = await client.GetAsync("/api/v1/reports/employer/summary");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
