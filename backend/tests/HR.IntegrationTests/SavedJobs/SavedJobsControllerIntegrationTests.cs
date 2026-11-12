using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.SavedJobs.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Xunit;

namespace HR.IntegrationTests.SavedJobs;

[Collection(IntegrationTestCollection.Name)]
public class SavedJobsControllerIntegrationTests : IAsyncLifetime
{
    private const int CandidateUserId = 1;

    private readonly HrApiFactory _factory;
    private HttpClient _client = null!;

    public SavedJobsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCandidateAsync(db, CandidateUserId));
        _client = await _factory.CreateClientForUserAsync(CandidateUserId);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ToggleSave_NonExistentJob_ShouldReturn404NotFound()
    {
        // Act
        var response = await _client.PostAsync("/api/v1/jobs/99999/save", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetSavedJobs_WithExpiredJob_ShouldReturn200OKAndStatusExpired()
    {
        // Arrange
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Test Company");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 10, employerId: 10, companyId: 100);
            db.Jobs.Add(TestDatabaseHelper.NewJob(1, companyId: 100, employerId: 10, "Expired Dev Position",
                JobStatus.EXPIRED, DateTime.Today.AddDays(-5)));
            db.SavedJobs.Add(new SavedJob { CandidateId = CandidateUserId, JobId = 1, SavedAt = DateTime.Now });
            await db.SaveChangesAsync();
        });

        // Act
        var response = await _client.GetAsync("/api/v1/jobs/saved");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<SavedJobDto>>>();
        result.Should().NotBeNull();
        result!.Success.Should().BeTrue();
        result.Data.Should().NotBeNull();
        result.Data!.Items.Should().HaveCount(1);
        result.Data.Items[0].JobStatus.Should().Be("EXPIRED");
    }

    [Fact]
    public async Task GetSavedJobs_WhenAnonymous_ShouldReturn401Unauthorized()
    {
        // Act
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/jobs/saved");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
