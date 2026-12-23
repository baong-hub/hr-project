using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Applications;
using HR.Application.Applications.Commands.SubmitApplication;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Applications;

[Collection(IntegrationTestCollection.Name)]
public class ApplicationsControllerIntegrationTests : IAsyncLifetime
{
    private readonly HrApiFactory _factory;

    public ApplicationsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Post_WhenValidRequest_ShouldReturn201Created()
    {
        // Arrange
        const int candidateUserId = 1;
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Job Provider");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 10, employerId: 10, companyId: 100);
            db.Jobs.Add(TestDatabaseHelper.NewJob(10, companyId: 100, employerId: 10, "Integration Test Dev"));

            await TestDatabaseHelper.CreateCandidateAsync(db, candidateUserId);
            db.CandidateCvs.Add(new CandidateCv { Id = 100, CandidateId = candidateUserId, CvTitle = "Test CV", FileUrl = "http://localhost/test.pdf" });
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(candidateUserId);

        var command = new SubmitApplicationCommand(JobId: 10, CandidateCvId: 100, CoverLetter: "I would love to join!");

        // Act
        var response = await client.PostAsJsonAsync("/api/v1/applications", command);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<ApplicationDto>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeTrue();
        apiResult.Data.Should().NotBeNull();
        apiResult.Data!.JobId.Should().Be(10);
        apiResult.Data.CandidateCvId.Should().Be(100);
        apiResult.Data.Status.Should().Be(ApplicationStatus.APPLIED.ToString());
    }

    // APP-IT-013 [BUG-APP-01]
    [Fact]
    public async Task Post_HaiRequestDongThoi_MotThanhCongMotTraVe409()
    {
        const int candidateUserId = 1;
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Job Provider");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 10, employerId: 10, companyId: 100);
            db.Jobs.Add(TestDatabaseHelper.NewJob(10, companyId: 100, employerId: 10, "Concurrent Dev"));
            await TestDatabaseHelper.CreateCandidateAsync(db, candidateUserId);
            db.CandidateCvs.Add(new CandidateCv { Id = 100, CandidateId = candidateUserId, CvTitle = "CV", FileUrl = "http://localhost/test.pdf" });
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(candidateUserId);
        var command = new SubmitApplicationCommand(JobId: 10, CandidateCvId: 100, CoverLetter: null);

        // Bấm "Nộp hồ sơ" nhiều lần gần như cùng lúc
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => client.PostAsJsonAsync("/api/v1/applications", command)));

        responses.Select(r => r.StatusCode).Should().NotContain(HttpStatusCode.InternalServerError);
        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        foreach (var conflict in responses.Where(r => r.StatusCode != HttpStatusCode.Created))
        {
            conflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await conflict.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("APPLICATION_ALREADY_SUBMITTED");
        }
        await _factory.WithDbAsync(async db =>
            (await db.Applications.CountAsync(a => a.JobId == 10 && a.CandidateId == candidateUserId)).Should().Be(1));
    }

    [Fact]
    public async Task Post_WhenEmployerApplies_ShouldReturn403Forbidden()
    {
        // Arrange: employers do not hold "job:apply" (applications:create).
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Job Provider");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 10, employerId: 10, companyId: 100);
            db.Jobs.Add(TestDatabaseHelper.NewJob(10, companyId: 100, employerId: 10, "Integration Test Dev"));
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(10);

        // Act
        var response = await client.PostAsJsonAsync("/api/v1/applications", new SubmitApplicationCommand(10, 100, null));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>Company 100 + its employer (user 20) + a job with one APPLIED application from candidate 2.</summary>
    private Task SeedApplicationAsync(int applicationId, int jobCompanyId, int jobEmployerId) => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateCandidateAsync(db, 2);
        var cv = new CandidateCv { Id = 1, CandidateId = 2, CvTitle = "CV", FileUrl = "http://localhost/cv.pdf" };
        db.CandidateCvs.Add(cv);
        db.Jobs.Add(TestDatabaseHelper.NewJob(applicationId, jobCompanyId, jobEmployerId, "Integration Test Dev"));
        await db.SaveChangesAsync();

        db.Applications.Add(new HR.Domain.Entities.Application
        {
            Id = applicationId,
            JobId = applicationId,
            CandidateId = 2,
            CandidateCvId = cv.Id,
            Status = ApplicationStatus.APPLIED,
        });
        await db.SaveChangesAsync();
    });

    [Fact]
    public async Task Patch_WhenOwnerEmployerUpdates_ShouldReturn200Ok()
    {
        // Arrange
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Job Provider");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 20, employerId: 20, companyId: 100);
        });
        await SeedApplicationAsync(applicationId: 50, jobCompanyId: 100, jobEmployerId: 20);
        var client = await _factory.CreateClientForUserAsync(20);

        // Act
        var response = await client.PatchAsJsonAsync("/api/v1/applications/50/status", new ChangeApplicationStatusDto("SCREENING"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<bool>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeTrue();
        apiResult.Data.Should().BeTrue();

        var status = await _factory.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => a.Id == 50).Select(a => a.Status).SingleAsync());
        status.Should().Be(ApplicationStatus.SCREENING);
    }

    [Fact]
    public async Task Patch_WhenNonOwnerEmployerUpdates_ShouldReturn403Forbidden()
    {
        // Arrange: current user is an employer of company 100; the job belongs to company 200.
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Job Provider");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 20, employerId: 20, companyId: 100);
            await TestDatabaseHelper.CreateCompanyAsync(db, 200, "Other Corp");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 30, employerId: 30, companyId: 200);
        });
        await SeedApplicationAsync(applicationId: 60, jobCompanyId: 200, jobEmployerId: 30);
        var client = await _factory.CreateClientForUserAsync(20);

        // Act
        var response = await client.PatchAsJsonAsync("/api/v1/applications/60/status", new ChangeApplicationStatusDto("SCREENING"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var status = await _factory.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => a.Id == 60).Select(a => a.Status).SingleAsync());
        status.Should().Be(ApplicationStatus.APPLIED);
    }

    [Fact]
    public async Task Patch_WhenCandidateUpdates_ShouldReturn403Forbidden()
    {
        // Arrange: candidates do not hold "job:manage".
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Job Provider");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 20, employerId: 20, companyId: 100);
        });
        await SeedApplicationAsync(applicationId: 70, jobCompanyId: 100, jobEmployerId: 20);
        var client = await _factory.CreateClientForUserAsync(2);

        // Act
        var response = await client.PatchAsJsonAsync("/api/v1/applications/70/status", new ChangeApplicationStatusDto("HIRED"));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
