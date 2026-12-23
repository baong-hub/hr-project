using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Jobs.Commands.CreateJob;
using HR.Application.Jobs.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Jobs;

/// <summary>POST / PUT / DELETE /api/v1/jobs và PATCH /api/v1/jobs/{id}/status.</summary>
[Collection(IntegrationTestCollection.Name)]
public class JobsCommandIntegrationTests : IAsyncLifetime
{
    private const int CompanyA = 100, EmployerUserA = 10, EmployerA = 100;
    private const int CompanyB = 200, EmployerUserB = 20, EmployerB = 200;
    private const int AdminUserId = 1, CandidateUserId = 30;

    private readonly HrApiFactory _factory;

    public JobsCommandIntegrationTests(HrApiFactory factory)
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
        ExpiredAt: DateTime.Today.AddDays(30));

    private static object UpdateBody(int id, string title = "Integration Test Backend Developer") => new
    {
        id,
        title,
        description = "Integration test description field with at least fifty characters long.",
        requirements = "Integration test requirements field with at least fifty characters long.",
        salaryFrom = 20000000,
        salaryTo = 30000000,
        city = "Hà Nội",
        expiredAt = DateTime.Today.AddDays(15),
    };

    /// <summary>Admin, NTD công ty A, NTD công ty B, ứng viên; cùng các tin truyền vào.</summary>
    private Task SeedAsync(params Job[] jobs) => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateUserAsync(db, AdminUserId, "admin@example.com", TestRoles.SuperAdmin);
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyA, "Cong ty A");
        await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserA, EmployerA, CompanyA);
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyB, "Cong ty B");
        await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserB, EmployerB, CompanyB);
        await TestDatabaseHelper.CreateCandidateAsync(db, CandidateUserId);
        db.Jobs.AddRange(jobs);
        await db.SaveChangesAsync();
    });

    private static Job JobA(int id, JobStatus status, string title = "Integration Test Backend Developer", DateTime? expiredAt = null) =>
        TestDatabaseHelper.NewJob(id, CompanyA, EmployerA, title, status, expiredAt);

    private Task<Job> LoadJobAsync(int id) =>
        _factory.WithDbAsync(db => db.Jobs.IgnoreQueryFilters().AsNoTracking().SingleAsync(j => j.Id == id));

    private static async Task<ApiError> ReadErrorAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!;

    // ---------------- POST /api/v1/jobs ----------------

    // JOB-IT-017
    [Fact]
    public async Task Post_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/jobs", NewCreateJobCommand());

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _factory.WithDbAsync(db => db.Jobs.CountAsync())).Should().Be(0);
    }

    // JOB-IT-018
    [Fact]
    public async Task Post_CongTyChuaXacMinh_TraVe403()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, CompanyA, "Cong ty chua xac minh", verified: false);
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserA, EmployerA, CompanyA);
        });
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/jobs", NewCreateJobCommand());

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ReadErrorAsync(response)).Code.Should().Be("FORBIDDEN"); // middleware trả mã chung cho JOB_EMPLOYER_NOT_ACTIVE
        (await _factory.WithDbAsync(db => db.Jobs.CountAsync())).Should().Be(0);
    }

    // JOB-IT-019
    [Fact]
    public async Task Post_HanNopDuoi7Ngay_TraVe400()
    {
        await SeedAsync();
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/jobs", NewCreateJobCommand() with { ExpiredAt = DateTime.Today.AddDays(3) });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await ReadErrorAsync(response);
        error.Code.Should().Be("VALIDATION_FAILED");
        error.Details.Should().Contain(d => d.Field.Equals("ExpiredAt", StringComparison.OrdinalIgnoreCase));
        (await _factory.WithDbAsync(db => db.Jobs.CountAsync())).Should().Be(0);
    }

    // JOB-IT-021
    [Fact]
    public async Task Post_GoiFreeDaDuTinMo_TraVe403()
    {
        // Không có gói trả phí -> FREE (tối đa 3 tin đang mở: PUBLISHED / PENDING_REVIEW / PAUSED)
        await SeedAsync(
            JobA(1, JobStatus.PUBLISHED),
            JobA(2, JobStatus.PENDING_REVIEW),
            JobA(3, JobStatus.PAUSED));
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/jobs", NewCreateJobCommand());

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ReadErrorAsync(response)).Code.Should().Be("FORBIDDEN"); // middleware trả mã chung cho PLAN_JOB_LIMIT_REACHED
        (await _factory.WithDbAsync(db => db.Jobs.CountAsync())).Should().Be(3);
    }

    // JOB-IT-022
    [Fact]
    public async Task Post_TieuDe151KyTu_TraVe400()
    {
        await SeedAsync();
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/jobs", NewCreateJobCommand() with { Title = new string('A', 151) });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await ReadErrorAsync(response);
        error.Code.Should().Be("VALIDATION_FAILED");
        error.Details.Should().Contain(d => d.Field.Equals("Title", StringComparison.OrdinalIgnoreCase));
        (await _factory.WithDbAsync(db => db.Jobs.CountAsync())).Should().Be(0);
    }

    // ---------------- PUT /api/v1/jobs/{id} ----------------

    // JOB-IT-023
    [Fact]
    public async Task Put_ChuTinSuaTieuDeTinDaDang_ChuyenVeChoDuyet()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED));
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PutAsJsonAsync("/api/v1/jobs/1", UpdateBody(1, "Senior Backend Developer (đổi tiêu đề)"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();
        var job = await LoadJobAsync(1);
        job.Title.Should().Be("Senior Backend Developer (đổi tiêu đề)");
        job.Status.Should().Be(JobStatus.PENDING_REVIEW);
        job.ModerationStatus.Should().Be("PENDING_REVIEW");
    }

    // JOB-IT-024
    [Fact]
    public async Task Put_IdUrlKhacBody_TraVe400()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED), JobA(2, JobStatus.PUBLISHED));
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PutAsJsonAsync("/api/v1/jobs/1", UpdateBody(2, "Doi tieu de"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await ReadErrorAsync(response);
        error.Code.Should().Be("VALIDATION_FAILED");
        error.Details.Should().Contain(d => d.Field == "id");
        (await LoadJobAsync(2)).Title.Should().Be("Integration Test Backend Developer");
    }

    // JOB-IT-025
    [Fact]
    public async Task Put_NhaTuyenDungCongTyKhac_TraVe403VaKhongDoi()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED));
        var client = await _factory.CreateClientForUserAsync(EmployerUserB);

        var response = await client.PutAsJsonAsync("/api/v1/jobs/1", UpdateBody(1, "Bi sua boi cong ty B"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ReadErrorAsync(response)).Code.Should().Be("FORBIDDEN"); // middleware trả mã chung cho JOB_FORBIDDEN_MODIFICATION
        var job = await LoadJobAsync(1);
        job.Title.Should().Be("Integration Test Backend Developer");
        job.Status.Should().Be(JobStatus.PUBLISHED);
    }

    // JOB-IT-026
    [Fact]
    public async Task Put_UngVien_TraVe403()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED));
        var client = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await client.PutAsJsonAsync("/api/v1/jobs/1", UpdateBody(1, "Ung vien sua"));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await LoadJobAsync(1)).Title.Should().Be("Integration Test Backend Developer");
    }

    // JOB-IT-027
    [Fact]
    public async Task Put_TinKhongTonTai_TraVe404()
    {
        await SeedAsync();
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PutAsJsonAsync("/api/v1/jobs/99999", UpdateBody(99999));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadErrorAsync(response)).Code.Should().Be("JOB_NOT_FOUND");
    }

    // ---------------- DELETE /api/v1/jobs/{id} ----------------

    // JOB-IT-031
    [Fact]
    public async Task Delete_TinDaCoHoSo_TraVe400VaKhongXoa()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED));
        await _factory.WithDbAsync(async db =>
        {
            db.CandidateCvs.Add(new CandidateCv { Id = 1, CandidateId = CandidateUserId, CvTitle = "CV", FileUrl = "http://localhost/cv.pdf" });
            await db.SaveChangesAsync();
            db.Applications.Add(new HR.Domain.Entities.Application { JobId = 1, CandidateId = CandidateUserId, CandidateCvId = 1 });
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.DeleteAsync("/api/v1/jobs/1");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadErrorAsync(response)).Code.Should().Be("JOB_HAS_APPLICATIONS");
        var job = await LoadJobAsync(1);
        job.DeletedAt.Should().BeNull();
        job.Status.Should().Be(JobStatus.PUBLISHED);
    }

    // JOB-IT-032
    [Fact]
    public async Task Delete_ChuaDangNhap_TraVe401()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED));

        var response = await _factory.CreateAnonymousClient().DeleteAsync("/api/v1/jobs/1");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await LoadJobAsync(1)).DeletedAt.Should().BeNull();
    }

    // JOB-IT-033
    [Fact]
    public async Task Delete_TinDaXoaMem_TraVe404()
    {
        var job = JobA(1, JobStatus.CLOSED);
        job.DeletedAt = DateTime.Now.AddDays(-1);
        job.DeletedBy = EmployerUserA;
        await SeedAsync(job);
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.DeleteAsync("/api/v1/jobs/1");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadErrorAsync(response)).Code.Should().Be("JOB_NOT_FOUND");
    }

    // JOB-IT-034
    [Fact]
    public async Task Delete_ChuTinXoaTinChuaCoHoSo_XoaMemVaAnKhoiBangTin()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED, "Tin se bi xoa"));
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.DeleteAsync("/api/v1/jobs/1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();
        var job = await LoadJobAsync(1);
        job.Status.Should().Be(JobStatus.CLOSED);
        job.DeletedAt.Should().NotBeNull();
        job.DeletedBy.Should().Be(EmployerUserA);

        var publicList = await _factory.CreateAnonymousClient().GetAsync("/api/v1/jobs?pageSize=34&source=job-it-034");
        publicList.StatusCode.Should().Be(HttpStatusCode.OK);
        var page = (await publicList.Content.ReadFromJsonAsync<ApiResponse<PagedResult<JobDto>>>())!.Data!;
        page.Items.Select(j => j.Id).Should().NotContain(1);
    }

    // ---------------- PATCH /api/v1/jobs/{id}/status ----------------

    // JOB-IT-035
    [Fact]
    public async Task ChangeStatus_ChuTinTamDungTinDaDang_ThanhPaused()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED));
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PatchAsJsonAsync("/api/v1/jobs/1/status", new { id = 1, status = "PAUSED" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await LoadJobAsync(1)).Status.Should().Be(JobStatus.PAUSED);
    }

    // JOB-IT-036
    [Fact]
    public async Task ChangeStatus_ChuTinTuXuatBanTinChoDuyet_TraVe403()
    {
        await SeedAsync(JobA(1, JobStatus.PENDING_REVIEW));
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PatchAsJsonAsync("/api/v1/jobs/1/status", new { id = 1, status = "PUBLISHED" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ReadErrorAsync(response)).Code.Should().Be("FORBIDDEN"); // middleware trả mã chung cho JOB_INVALID_STATUS_TRANSITION
        (await LoadJobAsync(1)).Status.Should().Be(JobStatus.PENDING_REVIEW);
    }

    // JOB-IT-037
    [Fact]
    public async Task ChangeStatus_AdminTuChoiKhongLyDo_TraVe400()
    {
        await SeedAsync(JobA(1, JobStatus.PENDING_REVIEW));
        var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        var response = await admin.PatchAsJsonAsync("/api/v1/jobs/1/status", new { id = 1, status = "REJECTED", note = "" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await ReadErrorAsync(response);
        error.Code.Should().Be("VALIDATION_FAILED");
        error.Details.Should().Contain(d => d.Field.Equals("Note", StringComparison.OrdinalIgnoreCase));
        (await LoadJobAsync(1)).Status.Should().Be(JobStatus.PENDING_REVIEW);
    }

    // JOB-IT-038
    [Fact]
    public async Task ChangeStatus_TrangThaiKhongHopLe_TraVe400()
    {
        await SeedAsync(JobA(1, JobStatus.PENDING_REVIEW));
        var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        var response = await admin.PatchAsJsonAsync("/api/v1/jobs/1/status", new { id = 1, status = "ABC" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await ReadErrorAsync(response);
        error.Code.Should().Be("VALIDATION_FAILED");
        error.Details.Should().Contain(d => d.Field.Equals("Status", StringComparison.OrdinalIgnoreCase));
    }

    // JOB-IT-039
    [Fact]
    public async Task ChangeStatus_IdKhongKhop_TraVe400()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED), JobA(2, JobStatus.PUBLISHED));
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PatchAsJsonAsync("/api/v1/jobs/1/status", new { id = 2, status = "PAUSED" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await ReadErrorAsync(response);
        error.Code.Should().Be("VALIDATION_FAILED");
        error.Details.Should().Contain(d => d.Field == "id");
        (await LoadJobAsync(1)).Status.Should().Be(JobStatus.PUBLISHED);
        (await LoadJobAsync(2)).Status.Should().Be(JobStatus.PUBLISHED);
    }

    // JOB-IT-040
    [Fact]
    public async Task ChangeStatus_UngVien_TraVe403()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED));
        var client = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await client.PatchAsJsonAsync("/api/v1/jobs/1/status", new { id = 1, status = "CLOSED" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await LoadJobAsync(1)).Status.Should().Be(JobStatus.PUBLISHED);
    }

    // JOB-IT-041
    [Fact]
    public async Task ChangeStatus_AdminXuatBanTinQuaHan_TraVe400()
    {
        await SeedAsync(JobA(1, JobStatus.PENDING_REVIEW, expiredAt: DateTime.Today.AddDays(-1)));
        var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        var response = await admin.PatchAsJsonAsync("/api/v1/jobs/1/status", new { id = 1, status = "PUBLISHED" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadErrorAsync(response)).Code.Should().Be("JOB_ALREADY_EXPIRED");
        (await LoadJobAsync(1)).Status.Should().Be(JobStatus.PENDING_REVIEW);
    }
}
