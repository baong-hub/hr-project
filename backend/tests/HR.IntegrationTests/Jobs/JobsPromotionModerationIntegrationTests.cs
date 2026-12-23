using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Jobs.Commands.PromoteJob;
using HR.Application.Jobs.Queries.GetFraudModerationDashboard;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Jobs;

/// <summary>POST /jobs/{id}/view, /jobs/{id}/promote, GET /jobs/moderation-dashboard, POST /jobs/{id}/moderate.</summary>
[Collection(IntegrationTestCollection.Name)]
public class JobsPromotionModerationIntegrationTests : IAsyncLifetime
{
    private const int CompanyA = 100, EmployerUserA = 10, EmployerA = 100;
    private const int CompanyB = 200, EmployerUserB = 20, EmployerB = 200;
    private const int AdminUserId = 1, CandidateUserId = 30;

    private static readonly JsonSerializerOptions JsonWithStringEnums = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HrApiFactory _factory;

    public JobsPromotionModerationIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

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

    private Task AddSubscriptionAsync(int companyId, SubscriptionPlan plan) => _factory.WithDbAsync(async db =>
    {
        db.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = companyId,
            PlanName = plan,
            StartDate = DateTime.Today.AddDays(-1),
            EndDate = DateTime.Today.AddDays(30),
        });
        await db.SaveChangesAsync();
    });

    private static Job JobA(int id, JobStatus status = JobStatus.PUBLISHED, string title = "Tin kiem thu") =>
        TestDatabaseHelper.NewJob(id, CompanyA, EmployerA, title, status);

    private Task<Job> LoadJobAsync(int id) =>
        _factory.WithDbAsync(db => db.Jobs.IgnoreQueryFilters().AsNoTracking().SingleAsync(j => j.Id == id));

    private Task<int> CountViewsAsync() => _factory.WithDbAsync(db => db.JobViewLogs.CountAsync());

    private static async Task<ApiError> ReadErrorAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!;

    // ---------------- POST /api/v1/jobs/{id}/view ----------------

    // JOB-IT-043
    [Fact]
    public async Task View_KhachXemLanDau_GhiMotLuotXem()
    {
        await SeedAsync(JobA(1));

        var response = await _factory.CreateAnonymousClient().PostAsync("/api/v1/jobs/1/view", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();
        var log = await _factory.WithDbAsync(db => db.JobViewLogs.AsNoTracking().SingleAsync());
        log.JobId.Should().Be(1);
        log.UserId.Should().BeNull();
        log.IpAddress.Should().NotBeNullOrWhiteSpace();
    }

    // JOB-IT-044
    [Fact]
    public async Task View_UngVienGoiLaiTrong10Giay_ChiGhiMotLan()
    {
        await SeedAsync(JobA(1));
        var client = await _factory.CreateClientForUserAsync(CandidateUserId);

        (await client.PostAsync("/api/v1/jobs/1/view", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsync("/api/v1/jobs/1/view", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        var logs = await _factory.WithDbAsync(db => db.JobViewLogs.AsNoTracking().ToListAsync());
        logs.Should().ContainSingle();
        logs[0].UserId.Should().Be(CandidateUserId);
    }

    // JOB-IT-045
    [Fact]
    public async Task View_ChuTinTuXem_KhongGhiLuotXem()
    {
        await SeedAsync(JobA(1));
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PostAsync("/api/v1/jobs/1/view", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await CountViewsAsync()).Should().Be(0);
    }

    // JOB-IT-046
    [Fact]
    public async Task View_TinKhongTonTai_Tra200VaKhongGhi()
    {
        await SeedAsync();

        var response = await _factory.CreateAnonymousClient().PostAsync("/api/v1/jobs/99999/view", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();
        (await CountViewsAsync()).Should().Be(0);
    }

    // ---------------- POST /api/v1/jobs/{id}/promote ----------------

    // JOB-IT-047
    [Fact]
    public async Task Promote_ChuTinCoGoiPro_DayTinNoiBat14Ngay()
    {
        await SeedAsync(JobA(1));
        await AddSubscriptionAsync(CompanyA, SubscriptionPlan.PRO);
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/jobs/1/promote", new { packageType = "FEATURED_14_DAYS" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = (await response.Content.ReadFromJsonAsync<ApiResponse<PromoteJobResultDto>>())!.Data!;
        dto.IsFeatured.Should().BeTrue();
        dto.FeaturedUntil.Should().BeCloseTo(DateTime.Now.AddDays(14), TimeSpan.FromMinutes(5));

        var job = await LoadJobAsync(1);
        job.IsFeatured.Should().BeTrue();
        job.FeaturedUntil.Should().BeCloseTo(DateTime.Now.AddDays(14), TimeSpan.FromMinutes(5));
        job.PriorityOrder.Should().BeGreaterThanOrEqualTo(10);
    }

    // JOB-IT-048
    [Fact]
    public async Task Promote_ChuaDangNhap_TraVe401()
    {
        await SeedAsync(JobA(1));

        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/jobs/1/promote", new { packageType = "FEATURED_14_DAYS" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await LoadJobAsync(1)).IsFeatured.Should().BeFalse();
    }

    // JOB-IT-049
    [Fact]
    public async Task Promote_CongTyChiCoGoiFree_TraVe403()
    {
        await SeedAsync(JobA(1));
        await AddSubscriptionAsync(CompanyA, SubscriptionPlan.FREE);
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/jobs/1/promote", new { packageType = "FEATURED_14_DAYS" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ReadErrorAsync(response)).Code.Should().Be("FORBIDDEN"); // middleware trả mã chung cho SUBSCRIPTION_REQUIRED
        var job = await LoadJobAsync(1);
        job.IsFeatured.Should().BeFalse();
        job.FeaturedUntil.Should().BeNull();
    }

    // JOB-IT-050
    [Fact]
    public async Task Promote_NhaTuyenDungCongTyKhac_TraVe403()
    {
        await SeedAsync(JobA(1));
        await AddSubscriptionAsync(CompanyB, SubscriptionPlan.PRO); // B có gói trả phí vẫn không được đẩy tin của A
        var client = await _factory.CreateClientForUserAsync(EmployerUserB);

        var response = await client.PostAsJsonAsync("/api/v1/jobs/1/promote", new { packageType = "FEATURED_14_DAYS" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ReadErrorAsync(response)).Code.Should().Be("FORBIDDEN");
        (await LoadJobAsync(1)).IsFeatured.Should().BeFalse();
    }

    // ---------------- GET /api/v1/jobs/moderation-dashboard ----------------

    // JOB-IT-052
    [Fact]
    public async Task Dashboard_Admin_SoDemDung()
    {
        var risky = JobA(1, JobStatus.PUBLISHED, "Tin rui ro cao");
        risky.RiskScore = 60;
        var flagged = JobA(2, JobStatus.PUBLISHED, "Tin bi danh dau");
        flagged.ModerationStatus = "FLAGGED_RISK";
        var pending = JobA(3, JobStatus.PENDING_REVIEW, "Tin cho duyet");
        var clean = JobA(4, JobStatus.PUBLISHED, "Tin sach");
        var deleted = JobA(5, JobStatus.CLOSED, "Tin da xoa");
        deleted.RiskScore = 90;
        deleted.DeletedAt = DateTime.Now;
        await SeedAsync(risky, flagged, pending, clean, deleted);
        await _factory.WithDbAsync(async db =>
        {
            db.ViolationReports.AddRange(
                new ViolationReport { ReporterId = CandidateUserId, TargetType = ViolationTargetType.JOB, TargetId = 1, Reason = "Lừa đảo", Status = ViolationStatus.PENDING },
                new ViolationReport { ReporterId = CandidateUserId, TargetType = ViolationTargetType.JOB, TargetId = 2, Reason = "Sai sự thật", Status = ViolationStatus.RESOLVED });
            await db.SaveChangesAsync();
        });
        var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        var response = await admin.GetAsync("/api/v1/jobs/moderation-dashboard");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = (await response.Content.ReadFromJsonAsync<ApiResponse<FraudModerationDashboardDto>>(JsonWithStringEnums))!.Data!;
        dto.TotalJobsCount.Should().Be(4);
        dto.FlaggedRiskJobsCount.Should().Be(2);
        dto.PendingReviewJobsCount.Should().Be(1);
        dto.CleanJobsCount.Should().Be(2);
        dto.PendingViolationReportsCount.Should().Be(1);
        dto.ResolvedViolationReportsCount.Should().Be(1);
        dto.FlaggedJobs.Should().Contain(j => j.Id == 1).And.Contain(j => j.Id == 2).And.NotContain(j => j.Id == 5);
        dto.RecentViolationReports.Should().HaveCount(2);
    }

    // JOB-IT-053
    [Fact]
    public async Task Dashboard_NhaTuyenDung_TraVe403()
    {
        await SeedAsync();
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.GetAsync("/api/v1/jobs/moderation-dashboard");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // JOB-IT-054
    [Fact]
    public async Task Dashboard_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/jobs/moderation-dashboard");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---------------- POST /api/v1/jobs/{id}/moderate ----------------

    // JOB-IT-055
    [Fact]
    public async Task Moderate_AdminKhoaTin_TuChoiThongBaoVaGhiLog()
    {
        await SeedAsync(JobA(1, JobStatus.PUBLISHED, "Viec nhe luong cao"));
        var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        var response = await admin.PostAsJsonAsync("/api/v1/jobs/1/moderate", new { action = "REJECT_LOCK", note = "Lừa đảo" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var job = await LoadJobAsync(1);
        job.Status.Should().Be(JobStatus.REJECTED);
        job.ModerationStatus.Should().Be("REJECTED_FRAUD");
        job.ModerationNotes.Should().Be("Lừa đảo");
        job.ModeratedAt.Should().NotBeNull();

        await _factory.WithDbAsync(async db =>
        {
            (await db.Notifications.CountAsync(n => n.UserId == EmployerUserA)).Should().Be(1);
            var logs = await db.LogActivities.Where(l => l.Action == "MODERATE_REJECT_LOCK").ToListAsync();
            logs.Should().ContainSingle();
            logs[0].EntityId.Should().Be(1);
            logs[0].UserId.Should().Be(AdminUserId);
        });
    }

    // JOB-IT-056
    [Fact]
    public async Task Moderate_NhaTuyenDungTuDuyet_TraVe403VaKhongDoi()
    {
        var job = JobA(1, JobStatus.PENDING_REVIEW);
        job.ModerationStatus = "PENDING_REVIEW";
        job.RiskScore = 50;
        await SeedAsync(job);
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.PostAsJsonAsync("/api/v1/jobs/1/moderate", new { action = "APPROVE" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var after = await LoadJobAsync(1);
        after.Status.Should().Be(JobStatus.PENDING_REVIEW);
        after.ModerationStatus.Should().Be("PENDING_REVIEW");
        after.RiskScore.Should().Be(50);
    }

    // JOB-IT-057
    [Fact]
    public async Task Moderate_HanhDongKhongHopLe_TraVe400()
    {
        await SeedAsync(JobA(1, JobStatus.PENDING_REVIEW));
        var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        var response = await admin.PostAsJsonAsync("/api/v1/jobs/1/moderate", new { action = "DELETE" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ReadErrorAsync(response)).Code.Should().Be("INVALID_ACTION");
        var job = await LoadJobAsync(1);
        job.Status.Should().Be(JobStatus.PENDING_REVIEW);
        job.DeletedAt.Should().BeNull();
    }

    // JOB-IT-058
    [Fact]
    public async Task Moderate_TinKhongTonTai_TraVe404()
    {
        await SeedAsync();
        var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        var response = await admin.PostAsJsonAsync("/api/v1/jobs/99999/moderate", new { action = "APPROVE" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ReadErrorAsync(response)).Code.Should().Be("JOB_NOT_FOUND");
    }
}
