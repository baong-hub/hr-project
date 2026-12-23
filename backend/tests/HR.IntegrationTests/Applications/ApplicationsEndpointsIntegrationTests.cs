using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Applications;
using HR.Application.Applications.Commands.SubmitApplication;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Xunit;

namespace HR.IntegrationTests.Applications;

/// <summary>
/// Integration test cho 6 route của ApplicationsController (GET list/detail, POST, PATCH status, withdraw, evaluate-ai).
/// Dữ liệu chung: công ty A (100, NTD user 20) và B (200, NTD user 30); ứng viên C (user 2, CV 1) và D (user 3, CV 2).
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class ApplicationsEndpointsIntegrationTests : IAsyncLifetime
{
    private const string BaseUrl = "/api/v1/applications";
    private const int CompanyA = 100, CompanyB = 200;
    private const int EmployerA = 20, EmployerB = 30; // userId == employerId
    private const int CandidateC = 2, CandidateD = 3;
    private const int CvOfC = 1, CvOfD = 2;
    private const int AdminUserId = 5;
    private const string NoPermissionRole = "IT - Không có quyền ứng tuyển";

    private readonly HrApiFactory _factory;

    public ApplicationsEndpointsIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // ───────────────────────── Helpers ─────────────────────────

    private Task SeedActorsAsync() => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyA, "Company A");
        await TestDatabaseHelper.CreateEmployerAsync(db, userId: EmployerA, employerId: EmployerA, companyId: CompanyA);
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyB, "Company B");
        await TestDatabaseHelper.CreateEmployerAsync(db, userId: EmployerB, employerId: EmployerB, companyId: CompanyB);
        await TestDatabaseHelper.CreateCandidateAsync(db, CandidateC, "Candidate C");
        await TestDatabaseHelper.CreateCandidateAsync(db, CandidateD, "Candidate D");
        db.CandidateCvs.Add(new CandidateCv { Id = CvOfC, CandidateId = CandidateC, CvTitle = "CV C", FileUrl = "http://localhost/c.pdf" });
        db.CandidateCvs.Add(new CandidateCv { Id = CvOfD, CandidateId = CandidateD, CvTitle = "CV D", FileUrl = "http://localhost/d.pdf" });
        await db.SaveChangesAsync();
    });

    private Task AddJobAsync(int id, int companyId, JobStatus status = JobStatus.PUBLISHED, DateTime? expiredAt = null) =>
        _factory.WithDbAsync(async db =>
        {
            var employerId = companyId == CompanyA ? EmployerA : EmployerB;
            db.Jobs.Add(TestDatabaseHelper.NewJob(id, companyId, employerId, $"Job {id}", status, expiredAt));
            await db.SaveChangesAsync();
        });

    private Task AddApplicationAsync(int id, int jobId, int candidateId, ApplicationStatus status = ApplicationStatus.APPLIED, DateTime? appliedAt = null) =>
        _factory.WithDbAsync(async db =>
        {
            db.Applications.Add(new HR.Domain.Entities.Application
            {
                Id = id,
                JobId = jobId,
                CandidateId = candidateId,
                CandidateCvId = candidateId == CandidateC ? CvOfC : CvOfD,
                Status = status,
                AppliedAt = appliedAt ?? DateTime.Now,
            });
            await db.SaveChangesAsync();
        });

    /// <summary>Tin 10 (công ty A) + đơn 1 của ứng viên C với trạng thái cho trước.</summary>
    private async Task SeedSingleApplicationAsync(ApplicationStatus status = ApplicationStatus.APPLIED)
    {
        await SeedActorsAsync();
        await AddJobAsync(10, CompanyA);
        await AddApplicationAsync(1, 10, CandidateC, status);
    }

    private Task<HttpClient> ClientAsync(int userId) => _factory.CreateClientForUserAsync(userId);

    private static async Task<ApiError> ReadErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        body.Should().NotBeNull();
        body!.Success.Should().BeFalse();
        return body.Error!;
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status);
        (await ReadErrorAsync(response)).Code.Should().Be(code);
    }

    private static async Task AssertValidationErrorOnAsync(HttpResponseMessage response, params string[] fields)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await ReadErrorAsync(response);
        error.Code.Should().Be("VALIDATION_FAILED");
        var detailFields = (error.Details ?? []).Select(d => d.Field).ToList();
        foreach (var field in fields)
        {
            detailFields.Should().Contain(f => string.Equals(f, field, StringComparison.OrdinalIgnoreCase));
        }
    }

    private Task<HR.Domain.Entities.Application> GetApplicationAsync(int id) =>
        _factory.WithDbAsync(db => db.Applications.AsNoTracking().SingleAsync(a => a.Id == id));

    // ───────────────────────── GET /applications ─────────────────────────

    // APP-IT-001
    [Fact]
    public async Task GetAll_UngVien_ChiTraDonCuaMinh()
    {
        await SeedActorsAsync();
        await AddJobAsync(10, CompanyA);
        await AddJobAsync(11, CompanyA);
        await AddApplicationAsync(1, 10, CandidateC, appliedAt: DateTime.Now.AddDays(-2));
        await AddApplicationAsync(2, 11, CandidateC, appliedAt: DateTime.Now.AddDays(-1));
        await AddApplicationAsync(3, 10, CandidateD);

        var response = await (await ClientAsync(CandidateC)).GetAsync(BaseUrl);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<List<ApplicationDto>>>();
        body!.Data!.Select(a => a.Id).Should().Equal(2, 1); // mới nhất trước
        body.Data.Should().OnlyContain(a => a.CandidateId == CandidateC);
    }

    // APP-IT-002
    [Fact]
    public async Task GetAll_NtdLocJobIdVaStatus_ChiTraDonCongTyMinh()
    {
        await SeedActorsAsync();
        await AddJobAsync(10, CompanyA);
        await AddJobAsync(11, CompanyA);
        await AddJobAsync(12, CompanyB);
        await AddApplicationAsync(1, 10, CandidateC, ApplicationStatus.SCREENING);
        await AddApplicationAsync(2, 10, CandidateD, ApplicationStatus.APPLIED);
        await AddApplicationAsync(3, 11, CandidateC, ApplicationStatus.SCREENING);
        await AddApplicationAsync(4, 12, CandidateD, ApplicationStatus.SCREENING);

        var client = await ClientAsync(EmployerA);
        var filtered = await client.GetAsync($"{BaseUrl}?jobId=10&status=screening");
        var all = await client.GetAsync(BaseUrl);

        filtered.StatusCode.Should().Be(HttpStatusCode.OK);
        (await filtered.Content.ReadFromJsonAsync<ApiResponse<List<ApplicationDto>>>())!.Data!
            .Select(a => a.Id).Should().Equal(1);
        (await all.Content.ReadFromJsonAsync<ApiResponse<List<ApplicationDto>>>())!.Data!
            .Select(a => a.Id).Should().BeEquivalentTo(new[] { 1, 2, 3 }); // không có đơn 4 của công ty B
    }

    // APP-IT-003
    [Fact]
    public async Task GetAll_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync(BaseUrl);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // APP-IT-004
    [Fact]
    public async Task GetAll_NguoiDungKhongCoQuyen_TraVe403()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.EnsureRoleWithPermissionsAsync(db, NoPermissionRole, 5);
            await TestDatabaseHelper.CreateUserAsync(db, 40, "noperm40@example.com", NoPermissionRole);
        });

        var response = await (await ClientAsync(40)).GetAsync(BaseUrl);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ───────────────────────── GET /applications/{id} ─────────────────────────

    // APP-IT-005
    [Fact]
    public async Task GetById_ChinhUngVien_TraVe200()
    {
        await SeedSingleApplicationAsync();

        var response = await (await ClientAsync(CandidateC)).GetAsync($"{BaseUrl}/1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = (await response.Content.ReadFromJsonAsync<ApiResponse<ApplicationDto>>())!.Data!;
        dto.Id.Should().Be(1);
        dto.Status.Should().Be("APPLIED");
        dto.Timeline.Should().HaveCount(6);
        dto.Timeline![0].IsCurrent.Should().BeTrue();
    }

    // APP-IT-006
    [Fact]
    public async Task GetById_NtdCongTyKhac_TraVe404()
    {
        await SeedSingleApplicationAsync();

        var response = await (await ClientAsync(EmployerB)).GetAsync($"{BaseUrl}/1");

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
    }

    // APP-IT-007
    [Fact]
    public async Task GetById_KhongTonTai_TraVe404()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).GetAsync($"{BaseUrl}/99999");

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
    }

    // APP-IT-008
    [Fact]
    public async Task GetById_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{BaseUrl}/1");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────────────────── POST /applications ─────────────────────────

    // APP-IT-011
    [Fact]
    public async Task Post_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient()
            .PostAsJsonAsync(BaseUrl, new SubmitApplicationCommand(10, CvOfC, null));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // APP-IT-012
    [Fact]
    public async Task Post_NopLanHai_TraVe409()
    {
        await SeedSingleApplicationAsync();

        var response = await (await ClientAsync(CandidateC))
            .PostAsJsonAsync(BaseUrl, new SubmitApplicationCommand(10, CvOfC, "Lần hai"));

        await AssertErrorAsync(response, HttpStatusCode.Conflict, "APPLICATION_ALREADY_SUBMITTED");
        (await _factory.WithDbAsync(db => db.Applications.CountAsync(a => a.JobId == 10 && a.CandidateId == CandidateC)))
            .Should().Be(1);
    }

    // APP-IT-014
    [Theory]
    [InlineData(JobStatus.PUBLISHED, -1)] // tin hết hạn hôm qua
    [InlineData(JobStatus.DRAFT, 15)]     // tin chưa đăng
    public async Task Post_TinHetHanHoacChuaDang_TraVe400(JobStatus status, int expiresInDays)
    {
        await SeedActorsAsync();
        await AddJobAsync(10, CompanyA, status, DateTime.Today.AddDays(expiresInDays));

        var response = await (await ClientAsync(CandidateC))
            .PostAsJsonAsync(BaseUrl, new SubmitApplicationCommand(10, CvOfC, null));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "JOB_NOT_ACTIVE");
        (await _factory.WithDbAsync(db => db.Applications.CountAsync())).Should().Be(0);
    }

    // APP-IT-015
    [Fact]
    public async Task Post_TinKhongTonTai_TraVe404()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC))
            .PostAsJsonAsync(BaseUrl, new SubmitApplicationCommand(99999, CvOfC, null));

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
    }

    // APP-IT-016
    [Fact]
    public async Task Post_CvCuaNguoiKhac_TraVe404()
    {
        await SeedActorsAsync();
        await AddJobAsync(10, CompanyA);

        var response = await (await ClientAsync(CandidateC))
            .PostAsJsonAsync(BaseUrl, new SubmitApplicationCommand(10, CvOfD, null));

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "CV_NOT_FOUND");
        (await _factory.WithDbAsync(db => db.Applications.CountAsync())).Should().Be(0);
    }

    // APP-IT-017
    [Fact]
    public async Task Post_DuLieuKhongHopLe_TraVe400()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC))
            .PostAsJsonAsync(BaseUrl, new SubmitApplicationCommand(0, CvOfC, new string('a', 3001)));

        await AssertValidationErrorOnAsync(response, "JobId", "CoverLetter");
    }

    // ───────────────────────── PATCH /applications/{id}/status ─────────────────────────

    // APP-IT-021
    [Fact]
    public async Task Patch_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient()
            .PatchAsJsonAsync($"{BaseUrl}/1/status", new ChangeApplicationStatusDto("SCREENING"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // APP-IT-022
    [Fact]
    public async Task Patch_DonKhongTonTai_TraVe404()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerA))
            .PatchAsJsonAsync($"{BaseUrl}/99999/status", new ChangeApplicationStatusDto("SCREENING"));

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
    }

    // APP-IT-023
    [Theory]
    [InlineData("SUBMITTED")]
    [InlineData("99")]
    public async Task Patch_TrangThaiKhongHopLe_TraVe400(string status)
    {
        await SeedSingleApplicationAsync();

        var response = await (await ClientAsync(EmployerA))
            .PatchAsJsonAsync($"{BaseUrl}/1/status", new ChangeApplicationStatusDto(status));

        await AssertValidationErrorOnAsync(response, "Status");
        (await GetApplicationAsync(1)).Status.Should().Be(ApplicationStatus.APPLIED);
    }

    // APP-IT-024
    [Fact]
    public async Task Patch_DonDaTuyen_TraVe400TrangThaiCuoi()
    {
        await SeedSingleApplicationAsync(ApplicationStatus.HIRED);

        var response = await (await ClientAsync(EmployerA))
            .PatchAsJsonAsync($"{BaseUrl}/1/status", new ChangeApplicationStatusDto("REJECTED"));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "APPLICATION_STATUS_FINAL");
        (await GetApplicationAsync(1)).Status.Should().Be(ApplicationStatus.HIRED);
    }

    // APP-IT-025
    [Fact]
    public async Task Patch_ChuyenLui_TraVe400()
    {
        await SeedSingleApplicationAsync(ApplicationStatus.INTERVIEW);

        var response = await (await ClientAsync(EmployerA))
            .PatchAsJsonAsync($"{BaseUrl}/1/status", new ChangeApplicationStatusDto("SCREENING"));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "APPLICATION_INVALID_STATUS_TRANSITION");
        (await GetApplicationAsync(1)).Status.Should().Be(ApplicationStatus.INTERVIEW);
    }

    // APP-IT-026
    [Fact]
    public async Task Patch_Admin_TraVe200()
    {
        await SeedSingleApplicationAsync();
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateUserAsync(db, AdminUserId, "admin5@example.com", TestRoles.SuperAdmin));

        var response = await (await ClientAsync(AdminUserId))
            .PatchAsJsonAsync($"{BaseUrl}/1/status", new ChangeApplicationStatusDto("REJECTED"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();
        var app = await GetApplicationAsync(1);
        app.Status.Should().Be(ApplicationStatus.REJECTED);
        app.UpdatedBy.Should().Be(AdminUserId);
    }

    // ───────────────────────── POST /applications/{id}/withdraw ─────────────────────────

    /// <summary>Đơn 1 (INTERVIEW) của C, lịch phỏng vấn 1 INTERVIEW_SCHEDULED, offer 1 PENDING.</summary>
    private async Task SeedWithdrawableApplicationAsync()
    {
        await SeedSingleApplicationAsync(ApplicationStatus.INTERVIEW);
        await _factory.WithDbAsync(async db =>
        {
            db.Interviews.Add(new Interview
            {
                Id = 1,
                ApplicationId = 1,
                RoundName = "Vòng 1",
                InterviewerId = EmployerA,
                StartTime = DateTime.Now.AddDays(2),
                EndTime = DateTime.Now.AddDays(2).AddHours(1),
                Status = InterviewStatus.INTERVIEW_SCHEDULED,
            });
            db.JobOffers.Add(new JobOffer
            {
                Id = 1,
                ApplicationId = 1,
                JobId = 10,
                CandidateId = CandidateC,
                CreatedByEmployerId = EmployerA,
                PositionTitle = "Developer",
                BasicSalary = 20000000,
                StartDate = DateTime.Today.AddDays(30),
                ExpiryDate = DateTime.Now.AddDays(7),
                Status = JobOfferStatus.PENDING,
            });
            await db.SaveChangesAsync();
        });
    }

    // APP-IT-027
    [Fact]
    public async Task Withdraw_ChinhUngVien_TraVe200VaHuyLichOffer()
    {
        await SeedWithdrawableApplicationAsync();

        var response = await (await ClientAsync(CandidateC))
            .PostAsJsonAsync($"{BaseUrl}/1/withdraw", new { reason = "Đã nhận việc khác" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();
        await _factory.WithDbAsync(async db =>
        {
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == 1)).Status.Should().Be(ApplicationStatus.WITHDRAWN);
            (await db.Interviews.AsNoTracking().SingleAsync(i => i.Id == 1)).Status.Should().Be(InterviewStatus.CANCELLED);
            var offer = await db.JobOffers.AsNoTracking().SingleAsync(o => o.Id == 1);
            offer.Status.Should().Be(JobOfferStatus.DECLINED);
            offer.CandidateResponseNote.Should().Be("Đã nhận việc khác");
        });
    }

    // APP-IT-028
    [Fact]
    public async Task Withdraw_KhongCoBody_TraVe200()
    {
        await SeedWithdrawableApplicationAsync();

        var response = await (await ClientAsync(CandidateC)).PostAsync($"{BaseUrl}/1/withdraw", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.WithDbAsync(async db =>
        {
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == 1)).Status.Should().Be(ApplicationStatus.WITHDRAWN);
            (await db.JobOffers.AsNoTracking().SingleAsync(o => o.Id == 1)).CandidateResponseNote.Should().Be("Ứng viên đã rút hồ sơ");
        });
    }

    // APP-IT-029
    [Fact]
    public async Task Withdraw_DonNguoiKhac_TraVe404()
    {
        await SeedWithdrawableApplicationAsync();

        var response = await (await ClientAsync(CandidateD))
            .PostAsJsonAsync($"{BaseUrl}/1/withdraw", new { reason = "x" });

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
        await _factory.WithDbAsync(async db =>
        {
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == 1)).Status.Should().Be(ApplicationStatus.INTERVIEW);
            (await db.Interviews.AsNoTracking().SingleAsync(i => i.Id == 1)).Status.Should().Be(InterviewStatus.INTERVIEW_SCHEDULED);
            (await db.JobOffers.AsNoTracking().SingleAsync(o => o.Id == 1)).Status.Should().Be(JobOfferStatus.PENDING);
        });
    }

    // APP-IT-030
    [Fact]
    public async Task Withdraw_DonDaTuyen_TraVe400()
    {
        await SeedSingleApplicationAsync(ApplicationStatus.HIRED);

        var response = await (await ClientAsync(CandidateC))
            .PostAsJsonAsync($"{BaseUrl}/1/withdraw", new { reason = "x" });

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "APPLICATION_STATUS_FINAL");
        (await GetApplicationAsync(1)).Status.Should().Be(ApplicationStatus.HIRED);
    }

    // APP-IT-031
    [Fact]
    public async Task Withdraw_LyDoQua500KyTu_TraVe400()
    {
        await SeedSingleApplicationAsync();

        var response = await (await ClientAsync(CandidateC))
            .PostAsJsonAsync($"{BaseUrl}/1/withdraw", new { reason = new string('a', 501) });

        await AssertValidationErrorOnAsync(response, "Reason");
        (await GetApplicationAsync(1)).Status.Should().Be(ApplicationStatus.APPLIED);
    }

    // APP-IT-032
    [Fact]
    public async Task Withdraw_NhaTuyenDung_TraVe403()
    {
        await SeedSingleApplicationAsync();

        var response = await (await ClientAsync(EmployerA))
            .PostAsJsonAsync($"{BaseUrl}/1/withdraw", new { reason = "x" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await GetApplicationAsync(1)).Status.Should().Be(ApplicationStatus.APPLIED);
    }

    // APP-IT-033
    [Fact]
    public async Task Withdraw_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient()
            .PostAsJsonAsync($"{BaseUrl}/1/withdraw", new { reason = "x" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────────────────── POST /applications/{id}/evaluate-ai ─────────────────────────

    /// <summary>
    /// Host phụ thay IAiService (Gemini) bằng bản giả. Host phụ chạy lại Program.cs (migrate + DataSeeder) trên cùng DB,
    /// nên khởi động nó TRƯỚC rồi mới reset + seed dữ liệu của test.
    /// </summary>
    private async Task<(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Host, IAiService Ai)> StartHostWithFakeAiAsync()
    {
        var ai = Substitute.For<IAiService>();
        ai.AnalyzeJobFitAsync(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new JobFitAnalysisResult
            {
                MatchScore = 88,
                MatchLevel = "HIGH",
                Summary = "Ứng viên phù hợp",
                Strengths = ["C#"],
                MissingSkills = ["Kubernetes"],
            });

        var host = _factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAiService>();
            services.AddSingleton(ai);
        }));
        host.CreateClient().Dispose(); // khởi động host (Program.cs chạy migrate + DataSeeder)
        await _factory.ResetDatabaseAsync();
        return (host, ai);
    }

    private async Task<HttpClient> CreateClientOnAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host, int userId)
    {
        var client = host.CreateClient();
        (await _factory.GetIdentityAsync(userId)).ApplyTo(client.DefaultRequestHeaders);
        return client;
    }

    private Task AddSubscriptionAsync(int companyId, SubscriptionPlan plan) => _factory.WithDbAsync(async db =>
    {
        db.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = companyId,
            PlanName = plan,
            AiScreening = plan != SubscriptionPlan.FREE,
            StartDate = DateTime.Today.AddDays(-1),
            EndDate = DateTime.Today.AddDays(30),
        });
        await db.SaveChangesAsync();
    });

    // APP-IT-034
    [Fact]
    public async Task EvaluateAi_NtdGoiPro_TraVe200VaLuuKetQua()
    {
        var (host, ai) = await StartHostWithFakeAiAsync();
        await using var hostScope = host;
        await SeedSingleApplicationAsync();
        await AddSubscriptionAsync(CompanyA, SubscriptionPlan.PRO);

        var response = await (await CreateClientOnAsync(host, EmployerA)).PostAsync($"{BaseUrl}/1/evaluate-ai", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = (await response.Content.ReadFromJsonAsync<ApiResponse<ApplicationDto>>())!.Data!;
        dto.MatchScore.Should().Be(88);
        dto.AiSummary.Should().Be("Ứng viên phù hợp");
        var app = await GetApplicationAsync(1);
        app.MatchScore.Should().Be(88);
        app.AiEvaluatedAt.Should().NotBeNull();
        await ai.Received(1).AnalyzeJobFitAsync(CandidateC, 10, Arg.Any<CancellationToken>());
    }

    // APP-IT-035
    [Fact]
    public async Task EvaluateAi_GoiFree_TraVe403()
    {
        var (host, ai) = await StartHostWithFakeAiAsync();
        await using var hostScope = host;
        await SeedSingleApplicationAsync();
        await AddSubscriptionAsync(CompanyA, SubscriptionPlan.FREE);

        var response = await (await CreateClientOnAsync(host, EmployerA)).PostAsync($"{BaseUrl}/1/evaluate-ai", content: null);

        // ExceptionHandlingMiddleware trả "FORBIDDEN" cho mọi ForbiddenException (mã PLAN_AI_NOT_INCLUDED không lên tới API)
        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        await ai.DidNotReceiveWithAnyArgs().AnalyzeJobFitAsync(default, default, default);
        (await GetApplicationAsync(1)).AiEvaluatedAt.Should().BeNull();
    }

    // APP-IT-036
    [Fact]
    public async Task EvaluateAi_NtdCongTyKhac_TraVe404()
    {
        await SeedSingleApplicationAsync();
        await AddSubscriptionAsync(CompanyB, SubscriptionPlan.PRO);

        var response = await (await ClientAsync(EmployerB)).PostAsync($"{BaseUrl}/1/evaluate-ai", content: null);

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "APPLICATION_NOT_FOUND");
    }

    // APP-IT-037
    [Fact]
    public async Task EvaluateAi_UngVien_TraVe403()
    {
        await SeedSingleApplicationAsync();

        var response = await (await ClientAsync(CandidateC)).PostAsync($"{BaseUrl}/1/evaluate-ai", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // APP-IT-038
    [Fact]
    public async Task EvaluateAi_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsync($"{BaseUrl}/1/evaluate-ai", content: null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
