using System;
using System.Net;
using System.Net.Http;
using System.Linq;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Reports.Dtos;
using HR.Domain.Entities;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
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

    // RPT-IT-021 [BUG-RPT-01]
    [Fact]
    public async Task GetDashboardStats_Admin_KhongLaySoLieuCongTySo1()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, 900, "admin900@example.com", TestRoles.SuperAdmin);
            // Công ty #1 có tin đang đăng: Admin không có hồ sơ NTD không được "mượn" số liệu này
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 901, employerId: 901, companyId: TestDatabaseHelper.DefaultCompanyId);
            db.Jobs.Add(TestDatabaseHelper.NewJob(901, companyId: TestDatabaseHelper.DefaultCompanyId, employerId: 901, "Tin công ty 1"));
            await db.SaveChangesAsync();
        });
        var admin = await _factory.CreateClientForUserAsync(900);

        var response = await admin.GetAsync("/api/v1/dashboard/stats");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await response.Content.ReadFromJsonAsync<ApiResponse<System.Text.Json.JsonElement>>())!.Data;
        data.GetProperty("userRole").GetString().Should().Be("ADMIN");
        data.GetProperty("totalJobsCount").GetInt32().Should().BeGreaterThan(0, "Admin có số liệu toàn hệ thống");
        data.GetProperty("activeJobsCount").GetInt32().Should().Be(0);
        data.GetProperty("totalApplicantsCount").GetInt32().Should().Be(0);
    }

    // ───────────── Helpers bổ sung ─────────────

    private static async Task<ApiResponse<System.Text.Json.JsonElement>> ReadAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<System.Text.Json.JsonElement>>())!;

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())?.Error?.Code;

    /// <summary>Ứng viên (user = candidate id) kèm CV id = candidate id.</summary>
    private static async Task AddCandidateWithCvAsync(HR.Infrastructure.Persistence.ApplicationDbContext db, int candidateId)
    {
        await TestDatabaseHelper.CreateCandidateAsync(db, candidateId);
        db.CandidateCvs.Add(new CandidateCv { Id = candidateId, CandidateId = candidateId, CvTitle = "CV", FileUrl = "http://localhost/cv.pdf" });
        await db.SaveChangesAsync();
    }

    private static HR.Domain.Entities.Application NewApplication(int id, int jobId, int candidateId, HR.Domain.Enums.ApplicationStatus status) => new()
    {
        Id = id, JobId = jobId, CandidateId = candidateId, CandidateCvId = candidateId, Status = status, AppliedAt = DateTime.Now.AddDays(-1),
    };

    private Task CreateSuperAdminAsync(int userId) =>
        _factory.WithDbAsync(db => TestDatabaseHelper.CreateUserAsync(db, userId, $"admin{userId}@example.com", TestRoles.SuperAdmin));

    // ───────────── /reports/employer/summary ─────────────

    // RPT-IT-006
    [Fact]
    public async Task GetEmployerSummary_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/reports/employer/summary");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // RPT-IT-007
    [Fact]
    public async Task GetEmployerSummary_NgaySaiDinhDang_TraVe400()
    {
        var response = await _client.GetAsync("/api/v1/reports/employer/summary?from=2026-13-45");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await ReadAsync(response);
        body.Error!.Code.Should().Be("VALIDATION_FAILED");
        body.Error.Details.Should().Contain(d => d.Field == "From");
    }

    // RPT-IT-008
    [Fact]
    public async Task GetEmployerSummary_AdminKhongCoHoSoNhaTuyenDung_TraVe403()
    {
        await CreateSuperAdminAsync(900);
        var admin = await _factory.CreateClientForUserAsync(900);

        var response = await admin.GetAsync("/api/v1/reports/employer/summary");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ErrorCodeAsync(response)).Should().Be("FORBIDDEN");
    }

    // ───────────── /reports/employer/funnel ─────────────

    private static int Stage(System.Text.Json.JsonElement data, string stage) =>
        data.GetProperty("stages").EnumerateArray().Single(s => s.GetProperty("stage").GetString() == stage).GetProperty("count").GetInt32();

    // RPT-IT-009
    [Fact]
    public async Task GetEmployerFunnel_CoDuLieu_TraPheuLuyKe()
    {
        await _factory.WithDbAsync(async db =>
        {
            await AddCandidateWithCvAsync(db, 201);
            await AddCandidateWithCvAsync(db, 202);
            await AddCandidateWithCvAsync(db, 203);
            db.Applications.AddRange(
                NewApplication(1, 1, 201, HR.Domain.Enums.ApplicationStatus.APPLIED),
                NewApplication(2, 1, 202, HR.Domain.Enums.ApplicationStatus.INTERVIEW),
                NewApplication(3, 1, 203, HR.Domain.Enums.ApplicationStatus.HIRED));
            await db.SaveChangesAsync();
        });

        var response = await _client.GetAsync("/api/v1/reports/employer/funnel");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadAsync(response)).Data;
        data.GetProperty("stages").EnumerateArray().Select(s => s.GetProperty("stage").GetString()).Should()
            .Equal("APPLIED", "SCREENING", "SHORTLISTED", "INTERVIEW", "OFFER", "HIRED", "REJECTED");
        Stage(data, "APPLIED").Should().Be(3);
        Stage(data, "INTERVIEW").Should().Be(2);
        Stage(data, "HIRED").Should().Be(1);
    }

    // RPT-IT-010
    [Fact]
    public async Task GetEmployerFunnel_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/reports/employer/funnel");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // RPT-IT-011
    [Fact]
    public async Task GetEmployerFunnel_UngVien_TraVe403()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCandidateAsync(db, 2));
        var candidate = await _factory.CreateClientForUserAsync(2);

        var response = await candidate.GetAsync("/api/v1/reports/employer/funnel");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // RPT-IT-012 [BUG-RPT-04]
    [Fact]
    public async Task GetEmployerFunnel_NgaySaiDinhDang_TraVe400()
    {
        var response = await _client.GetAsync("/api/v1/reports/employer/funnel?from=abc");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("VALIDATION_FAILED");
    }

    // RPT-IT-013
    [Fact]
    public async Task GetEmployerFunnel_ChiTinhDonCuaMinh()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 300, "Funnel B");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 30, employerId: 30, companyId: 300);
            db.Jobs.Add(TestDatabaseHelper.NewJob(30, companyId: 300, employerId: 30, "Tin NTD B"));
            await db.SaveChangesAsync();
            await AddCandidateWithCvAsync(db, 201);
            await AddCandidateWithCvAsync(db, 202);
            db.Applications.AddRange(
                NewApplication(1, 30, 201, HR.Domain.Enums.ApplicationStatus.APPLIED),
                NewApplication(2, 30, 202, HR.Domain.Enums.ApplicationStatus.HIRED));
            await db.SaveChangesAsync();
        });

        var response = await _client.GetAsync("/api/v1/reports/employer/funnel");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadAsync(response)).Data.GetProperty("stages").EnumerateArray()
            .Select(s => s.GetProperty("count").GetInt32()).Should().OnlyContain(c => c == 0);
    }

    // ───────────── /reports/admin/summary ─────────────

    // RPT-IT-016
    [Fact]
    public async Task GetAdminSummary_Range7_TraSoLieu7Ngay()
    {
        await CreateSuperAdminAsync(900);
        await _factory.WithDbAsync(async db =>
        {
            // Mọi công ty có sẵn (mặc định + công ty của NTD) coi như đã tạo từ lâu
            await db.Companies.IgnoreQueryFilters().ExecuteUpdateAsync(s => s.SetProperty(c => c.CreatedAt, DateTime.Now.AddDays(-100)));
            db.Companies.AddRange(
                new Company { Id = 501, Code = "N1", Name = "Mới 1", CreatedAt = DateTime.Now.AddDays(-2) },
                new Company { Id = 502, Code = "N2", Name = "Mới 2", CreatedAt = DateTime.Now.AddDays(-5) },
                new Company { Id = 503, Code = "N3", Name = "Cũ 10 ngày", CreatedAt = DateTime.Now.AddDays(-10) });
            await db.SaveChangesAsync();
        });
        var admin = await _factory.CreateClientForUserAsync(900);

        var response = await admin.GetAsync("/api/v1/reports/admin/summary?range=7");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadAsync(response)).Data;
        data.GetProperty("totalCompanies").GetInt32().Should().Be(2);
        data.GetProperty("companiesTrendPercentage").GetInt32().Should().Be(100); // (2 − 1) / 1
    }

    // RPT-IT-017
    [Fact]
    public async Task GetAdminSummary_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/reports/admin/summary");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // RPT-IT-018
    [Fact]
    public async Task GetAdminSummary_NgaySai_DungMacDinh30Ngay()
    {
        await CreateSuperAdminAsync(900);
        await _factory.WithDbAsync(async db =>
        {
            await db.Companies.IgnoreQueryFilters().ExecuteUpdateAsync(s => s.SetProperty(c => c.CreatedAt, DateTime.Now.AddDays(-100)));
            db.Companies.AddRange(
                new Company { Id = 501, Code = "N1", Name = "20 ngày", CreatedAt = DateTime.Now.AddDays(-20) },
                new Company { Id = 502, Code = "N2", Name = "40 ngày", CreatedAt = DateTime.Now.AddDays(-40) });
            await db.SaveChangesAsync();
        });
        var admin = await _factory.CreateClientForUserAsync(900);

        var response = await admin.GetAsync("/api/v1/reports/admin/summary?from=abc");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadAsync(response)).Data;
        data.GetProperty("totalCompanies").GetInt32().Should().Be(1);
        data.GetProperty("companiesTrendPercentage").GetInt32().Should().Be(0); // (1 − 1) / 1
    }

    // ───────────── /dashboard/stats ─────────────

    // RPT-IT-019
    [Fact]
    public async Task GetDashboardStats_UngVien_TraSoLieuCuaMinh()
    {
        await _factory.WithDbAsync(async db =>
        {
            db.Jobs.Add(TestDatabaseHelper.NewJob(2, companyId: 100, employerId: 10, "Tin 2"));
            await db.SaveChangesAsync();
            await AddCandidateWithCvAsync(db, 201);
            db.Applications.AddRange(
                NewApplication(1, 1, 201, HR.Domain.Enums.ApplicationStatus.APPLIED),
                NewApplication(2, 2, 201, HR.Domain.Enums.ApplicationStatus.INTERVIEW));
            db.SavedJobs.Add(new SavedJob { CandidateId = 201, JobId = 1 });
            await db.SaveChangesAsync();
        });
        var candidate = await _factory.CreateClientForUserAsync(201);

        var response = await candidate.GetAsync("/api/v1/dashboard/stats");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadAsync(response)).Data;
        data.GetProperty("userRole").GetString().Should().Be("CANDIDATE");
        data.GetProperty("appliedJobsCount").GetInt32().Should().Be(2);
        data.GetProperty("savedJobsCount").GetInt32().Should().Be(1);
        data.GetProperty("activeJobsCount").GetInt32().Should().Be(0);
        data.GetProperty("totalApplicantsCount").GetInt32().Should().Be(0);
        data.GetProperty("totalJobsCount").GetInt32().Should().Be(0);
        data.GetProperty("totalCandidatesCount").GetInt32().Should().Be(0);
    }

    // RPT-IT-020
    [Fact]
    public async Task GetDashboardStats_NhaTuyenDung_TraSoLieuCongTyMinh()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 50, employerId: 50, companyId: TestDatabaseHelper.DefaultCompanyId);
            db.Jobs.Add(TestDatabaseHelper.NewJob(50, companyId: TestDatabaseHelper.DefaultCompanyId, employerId: 50, "Tin công ty mặc định"));
            await db.SaveChangesAsync();
            await AddCandidateWithCvAsync(db, 201);
            db.Applications.Add(NewApplication(1, 50, 201, HR.Domain.Enums.ApplicationStatus.APPLIED));
            await db.SaveChangesAsync();
        });
        var employer = await _factory.CreateClientForUserAsync(50);

        var response = await employer.GetAsync("/api/v1/dashboard/stats");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadAsync(response)).Data;
        data.GetProperty("userRole").GetString().Should().Be("EMPLOYER");
        data.GetProperty("activeJobsCount").GetInt32().Should().Be(1);
        data.GetProperty("totalApplicantsCount").GetInt32().Should().Be(1);
    }

    // RPT-IT-022
    [Fact]
    public async Task GetDashboardStats_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/dashboard/stats");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── /salary-insights ─────────────

    private Task AddSalaryJobsAsync(params Job[] jobs) => _factory.WithDbAsync(async db =>
    {
        db.Jobs.AddRange(jobs);
        await db.SaveChangesAsync();
    });

    private static Job SalaryJob(int id, decimal from, decimal to, string categoryCode = "cong-nghe-thong-tin", string provinceCode = "ha-noi",
        HR.Domain.Enums.JobStatus status = HR.Domain.Enums.JobStatus.PUBLISHED, DateTime? deletedAt = null)
    {
        var job = TestDatabaseHelper.NewJob(id, companyId: 100, employerId: 10, $"Tin lương {id}", status);
        job.SalaryFrom = from;
        job.SalaryTo = to;
        job.Category = categoryCode == "cong-nghe-thong-tin" ? "Công nghệ thông tin" : "Kinh doanh";
        job.CategoryCode = categoryCode;
        job.ProvinceCode = provinceCode;
        job.City = provinceCode == "ha-noi" ? "Hà Nội" : "Hồ Chí Minh";
        job.DeletedAt = deletedAt;
        return job;
    }

    // RPT-IT-023
    [Fact]
    public async Task GetSalaryInsights_KhachVangLai_TraVe200()
    {
        await AddSalaryJobsAsync(
            SalaryJob(11, 10_000_000, 20_000_000),
            SalaryJob(12, 20_000_000, 30_000_000),
            SalaryJob(13, 30_000_000, 40_000_000));

        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/salary-insights");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadAsync(response)).Data;
        data.GetProperty("totalJobsAnalyzed").GetInt32().Should().Be(3);
        data.GetProperty("queryCategory").GetString().Should().Be("Tất cả ngành nghề");
        data.GetProperty("queryLocation").GetString().Should().Be("Toàn quốc");
    }

    // RPT-IT-024
    [Fact]
    public async Task GetSalaryInsights_LocNganhVaTinh_ChiDemTinKhop()
    {
        await AddSalaryJobsAsync(
            SalaryJob(11, 10_000_000, 20_000_000),
            SalaryJob(12, 20_000_000, 30_000_000),
            SalaryJob(13, 30_000_000, 40_000_000, provinceCode: "ho-chi-minh"),
            SalaryJob(14, 30_000_000, 40_000_000, categoryCode: "kinh-doanh-ban-hang"));

        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/salary-insights?category=cong-nghe-thong-tin&location=ha-noi");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadAsync(response)).Data.GetProperty("totalJobsAnalyzed").GetInt32().Should().Be(2);
    }

    // RPT-IT-025
    [Fact]
    public async Task GetSalaryInsights_KhongCoTinKhop_TraSo0()
    {
        await AddSalaryJobsAsync(SalaryJob(11, 10_000_000, 20_000_000));

        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/salary-insights?category=khong-ton-tai");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadAsync(response)).Data;
        data.GetProperty("totalJobsAnalyzed").GetInt32().Should().Be(0);
        data.GetProperty("byExperienceLevel").GetArrayLength().Should().Be(0);
        data.GetProperty("byCategory").GetArrayLength().Should().Be(0);
        data.GetProperty("topPayingSkills").GetArrayLength().Should().Be(0);
    }

    // RPT-IT-026
    [Fact]
    public async Task GetSalaryInsights_TinNhapVaDaXoa_KhongDuocTinh()
    {
        await AddSalaryJobsAsync(
            SalaryJob(11, 10_000_000, 20_000_000),
            SalaryJob(12, 20_000_000, 30_000_000, status: HR.Domain.Enums.JobStatus.DRAFT),
            SalaryJob(13, 30_000_000, 40_000_000, deletedAt: DateTime.Now));

        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/salary-insights");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadAsync(response)).Data.GetProperty("totalJobsAnalyzed").GetInt32().Should().Be(1);
    }
}
