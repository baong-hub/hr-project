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

    // JOB-IT-028 (kiểm thử lại BUG-JOB-01): tạm dừng → sửa nội dung → bật lại không được lách kiểm duyệt
    [Fact]
    public async Task UpdateThenPublish_TinTamDungSuaNoiDung_KhongLenPublished()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Big Corp", verified: true);
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 10, employerId: 100, companyId: 100);
            var job = TestDatabaseHelper.NewJob(80, 100, 100, "Backend Developer", JobStatus.PAUSED);
            job.ModerationStatus = "APPROVED";
            db.Jobs.Add(job);
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(10);

        var update = await client.PutAsJsonAsync("/api/v1/jobs/80", new
        {
            id = 80,
            title = "Việc nhẹ lương cao - chuyển khoản đặt cọc trước",
            description = "Integration test description field with at least fifty characters long.",
            requirements = "Integration test requirements field with at least fifty characters long.",
            salaryFrom = 20000000,
            salaryTo = 30000000,
            city = "Hà Nội",
            expiredAt = DateTime.Today.AddDays(15),
        });
        update.StatusCode.Should().Be(HttpStatusCode.OK);

        var job80 = await _factory.WithDbAsync(db => db.Jobs.AsNoTracking().SingleAsync(j => j.Id == 80));
        job80.Status.Should().Be(JobStatus.PENDING_REVIEW);
        job80.ModerationStatus.Should().Be("PENDING_REVIEW");

        var publish = await client.PatchAsJsonAsync("/api/v1/jobs/80/status", new { id = 80, status = "PUBLISHED" });

        publish.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await publish.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("FORBIDDEN"); // middleware trả mã chung cho ForbiddenException
        (await _factory.WithDbAsync(db => db.Jobs.AsNoTracking().SingleAsync(j => j.Id == 80))).Status.Should().NotBe(JobStatus.PUBLISHED);
    }

    private Task SeedAdminAndJobAsync(int jobId, JobStatus status) => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateUserAsync(db, 1, "admin@example.com", TestRoles.SuperAdmin);
        await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Big Corp", verified: true);
        await TestDatabaseHelper.CreateEmployerAsync(db, userId: 10, employerId: 100, companyId: 100);
        var job = TestDatabaseHelper.NewJob(jobId, companyId: 100, employerId: 100, "Tin kiểm thử");
        job.Status = status;
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
    });

    // JOB-IT-020 [BUG-JOB-03]
    [Fact]
    public async Task Post_LuongTuAmKhongCoLuongDen_TraVe400()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Big Corp", verified: true);
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 10, employerId: 100, companyId: 100);
        });
        var client = await _factory.CreateClientForUserAsync(10);

        var response = await client.PostAsJsonAsync("/api/v1/jobs", NewCreateJobCommand() with { SalaryFrom = -5, SalaryTo = null });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        body!.Error!.Code.Should().Be("VALIDATION_FAILED");
        (await _factory.WithDbAsync(db => db.Jobs.CountAsync())).Should().Be(0);
    }

    // JOB-IT-042 [BUG-JOB-02]
    [Fact]
    public async Task ChangeStatus_AdminTuChoiCoLyDo_LuuGhiChuKiemDuyet()
    {
        await SeedAdminAndJobAsync(90, JobStatus.PENDING_REVIEW);
        var admin = await _factory.CreateClientForUserAsync(1);

        var response = await admin.PatchAsJsonAsync("/api/v1/jobs/90/status", new { id = 90, status = "REJECTED", note = "Sai ngành" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.WithDbAsync(async db =>
        {
            var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == 90);
            job.Status.Should().Be(JobStatus.REJECTED);
            job.ModerationNotes.Should().Be("Sai ngành");
            job.ModeratedAt.Should().NotBeNull();
        });
    }

    // JOB-IT-051 [BUG-JOB-04]
    [Fact]
    public async Task Promote_GoiKhongXacDinh_TraVe400VaKhongDoi()
    {
        await SeedAdminAndJobAsync(91, JobStatus.PUBLISHED);
        var admin = await _factory.CreateClientForUserAsync(1);

        var response = await admin.PostAsJsonAsync("/api/v1/jobs/91/promote", new { packageType = "FOO" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("INVALID_PACKAGE_TYPE");
        await _factory.WithDbAsync(async db =>
        {
            var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == 91);
            job.IsFeatured.Should().BeFalse();
            job.IsUrgent.Should().BeFalse();
            job.PriorityOrder.Should().Be(0);
        });
    }
}
