using System;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Jobs.Commands.CreateJob;
using HR.Application.Jobs.Dtos;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Jobs;

[Collection(IntegrationTestCollection.Name)]
public class JobsControllerIntegrationTests : IAsyncLifetime
{
    private readonly HrApiFactory _factory;

    public JobsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static CreateJobCommand NewCreateJobCommand() => new(
        Title: "Integration Test Backend Developer",
        Description: "Integration test description field with at least fifty characters long.",
        Requirements: "Integration test requirements field with at least fifty characters long.",
        Benefits: "Standard lunch and health insurance.",
        SalaryFrom: 20000000,
        SalaryTo: 30000000,
        City: "Hà Nội",
        ExpiredAt: DateTime.Today.AddDays(30)
    );

    [Fact]
    public async Task Post_WhenActiveEmployer_ShouldReturn201Created()
    {
        // Arrange: employer of a verified company [BR-03]
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Big Corp", verified: true);
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 10, employerId: 100, companyId: 100);
        });
        var client = await _factory.CreateClientForUserAsync(10);

        // Act
        var response = await client.PostAsJsonAsync("/api/v1/jobs", NewCreateJobCommand());

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<JobDto>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeTrue();
        apiResult.Data.Should().NotBeNull();
        apiResult.Data!.Title.Should().Be("Integration Test Backend Developer");
        apiResult.Data.Status.Should().Be(JobStatus.PENDING_REVIEW.ToString());
    }

    [Fact]
    public async Task Post_WhenCandidate_ShouldReturn403Forbidden()
    {
        // Arrange: candidates do not hold "job:post" (jobs:create).
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCandidateAsync(db, 11));
        var client = await _factory.CreateClientForUserAsync(11);

        // Act
        var response = await client.PostAsJsonAsync("/api/v1/jobs", NewCreateJobCommand());

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var jobCount = await _factory.WithDbAsync(db => db.Jobs.CountAsync());
        jobCount.Should().Be(0);
    }

    [Fact]
    public async Task Get_WhenCandidateSearch_ShouldReturnOnlyPublishedJobs()
    {
        // Arrange
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 200, "Medium Corp");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 2, employerId: 200, companyId: 200);

            db.Jobs.AddRange(
                // 1. Published and not expired [BR-04]
                TestDatabaseHelper.NewJob(201, 200, 200, "Published Job", JobStatus.PUBLISHED, DateTime.Today.AddDays(15)),
                // 2. Pending review (should not be returned)
                TestDatabaseHelper.NewJob(202, 200, 200, "Pending Job", JobStatus.PENDING_REVIEW, DateTime.Today.AddDays(15)),
                // 3. Expired job (should not be returned)
                TestDatabaseHelper.NewJob(203, 200, 200, "Expired Job", JobStatus.PUBLISHED, DateTime.Today.AddDays(-1)));
            await db.SaveChangesAsync();
        });

        // Act (public endpoint)
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/jobs");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<JobDto>>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeTrue();
        apiResult.Data.Should().NotBeNull();
        apiResult.Data!.Items.Should().ContainSingle();
        apiResult.Data.Items[0].Title.Should().Be("Published Job");
    }
}
