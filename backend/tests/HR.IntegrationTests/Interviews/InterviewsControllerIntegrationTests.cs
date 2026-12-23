using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.IntegrationTests.Interviews;

/// <summary>
/// INT-IT-001..050: 10 route của InterviewsController (HTTP → MediatR → MySQL).
/// Dữ liệu: công ty A (100, NTD user 20 / employer 20), công ty B (101, NTD user 21 / employer 21),
/// ứng viên C (user 30) có đơn 60 vào tin 50 của công ty A; ứng viên D (user 31).
/// Lưu ý: middleware trả mã chung FORBIDDEN cho mọi ForbiddenException (kể cả INTERVIEW_FORBIDDEN của handler).
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class InterviewsControllerIntegrationTests : IAsyncLifetime
{
    private const int CompanyA = 100;
    private const int CompanyB = 101;
    private const int EmployerAUserId = 20;
    private const int EmployerBUserId = 21;
    private const int CandidateCUserId = 30;
    private const int CandidateDUserId = 31;
    private const int JobA = 50;
    private const int JobB = 51;
    private const int AppC = 60;
    private const string NoInterviewRole = "IT không PV";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HrApiFactory _factory;

    public InterviewsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await SeedAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ---------------- Seed & helpers ----------------

    private Task SeedAsync(ApplicationStatus appStatus = ApplicationStatus.SHORTLISTED) => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyA, "Alpha Corp");
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyB, "Beta Corp");
        await TestDatabaseHelper.CreateEmployerAsync(db, EmployerAUserId, employerId: 20, companyId: CompanyA);
        await TestDatabaseHelper.CreateEmployerAsync(db, EmployerBUserId, employerId: 21, companyId: CompanyB);
        await TestDatabaseHelper.CreateCandidateAsync(db, CandidateCUserId, "Le Van C");
        await TestDatabaseHelper.CreateCandidateAsync(db, CandidateDUserId, "Pham Van D");
        db.CandidateCvs.Add(new CandidateCv { Id = 1, CandidateId = CandidateCUserId, CvTitle = "CV C", FileUrl = "http://localhost/c.pdf" });
        db.CandidateCvs.Add(new CandidateCv { Id = 2, CandidateId = CandidateDUserId, CvTitle = "CV D", FileUrl = "http://localhost/d.pdf" });
        db.Jobs.Add(TestDatabaseHelper.NewJob(JobA, CompanyA, 20, "Senior Developer"));
        db.Jobs.Add(TestDatabaseHelper.NewJob(JobB, CompanyB, 21, "Backend Developer"));
        await db.SaveChangesAsync();
        db.Applications.Add(new ApplicationEntity { Id = AppC, JobId = JobA, CandidateId = CandidateCUserId, CandidateCvId = 1, Status = appStatus });
        await db.SaveChangesAsync();
    });

    private Task SetApplicationStatusAsync(int appId, ApplicationStatus status) => _factory.WithDbAsync(db =>
        db.Applications.Where(a => a.Id == appId).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status)));

    private Task<ApplicationEntity> AddApplicationAsync(int id, int jobId, int candidateId, int cvId, ApplicationStatus status) =>
        _factory.WithDbAsync(async db =>
        {
            var app = new ApplicationEntity { Id = id, JobId = jobId, CandidateId = candidateId, CandidateCvId = cvId, Status = status };
            db.Applications.Add(app);
            await db.SaveChangesAsync();
            return app;
        });

    private Task<int> AddInterviewAsync(int applicationId, InterviewStatus status, int interviewerId = 20, int round = 1,
        DateTime? start = null, string? notes = null) => _factory.WithDbAsync(async db =>
    {
        var s = start ?? DateTime.Today.AddDays(3).AddHours(9);
        var interview = new Interview
        {
            ApplicationId = applicationId,
            InterviewerId = interviewerId,
            RoundNumber = round,
            RoundName = $"Vòng {round}",
            StartTime = s,
            EndTime = s.AddHours(1),
            InterviewType = InterviewType.ONLINE,
            LocationOrLink = "https://meet.example.com/abc",
            Notes = notes,
            Status = status,
        };
        db.Interviews.Add(interview);
        await db.SaveChangesAsync();
        return interview.Id;
    });

    private Task<Interview> GetInterviewAsync(int id) =>
        _factory.WithDbAsync(db => db.Interviews.IgnoreQueryFilters().AsNoTracking().SingleAsync(i => i.Id == id));

    private Task<HttpClient> Client(int userId) => _factory.CreateClientForUserAsync(userId);

    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<JsonElement>(text, Json);
    }

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response)
    {
        var body = await BodyAsync(response);
        return body.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
            ? error.GetProperty("code").GetString()
            : null;
    }

    private static async Task<List<string>> ErrorFieldsAsync(HttpResponseMessage response)
    {
        var body = await BodyAsync(response);
        var details = body.GetProperty("error").GetProperty("details");
        return details.ValueKind == JsonValueKind.Array
            ? details.EnumerateArray().Select(d => d.GetProperty("field").GetString()!).ToList()
            : [];
    }

    private static async Task ShouldBeAsync(HttpResponseMessage response, HttpStatusCode status, string? code = null)
    {
        response.StatusCode.Should().Be(status, await response.Content.ReadAsStringAsync());
        if (code != null) (await ErrorCodeAsync(response)).Should().Be(code);
    }

    private static object ScheduleBody(int applicationId, DateTime start) => new
    {
        applicationId,
        startTime = start,
        endTime = start.AddHours(1),
        interviewType = "ONLINE",
        locationOrLink = "https://meet.google.com/abc",
        notes = "Mang laptop",
    };

    private static object EvaluationBody(string result) => new
    {
        technicalScore = 8, communicationScore = 9, problemSolvingScore = 7,
        experienceScore = 8, cultureFitScore = 9, salaryExpectationScore = 7,
        result, comments = "Tốt",
    };

    private static DateTime Tomorrow => DateTime.Today.AddDays(1).AddHours(9);

    // ---------------- 4.1 POST /api/v1/interviews ----------------

    // INT-IT-001
    [Fact]
    public async Task Post_KhiHopLe_Tra201VaChuyenDonSangInterview()
    {
        var client = await Client(EmployerAUserId);

        var response = await client.PostAsJsonAsync("/api/v1/interviews", ScheduleBody(AppC, Tomorrow));

        await ShouldBeAsync(response, HttpStatusCode.Created);
        var data = (await BodyAsync(response)).GetProperty("data");
        var id = data.GetProperty("id").GetInt32();
        data.GetProperty("status").GetString().Should().Be("INTERVIEW_INVITATION");
        response.Headers.Location!.ToString().Should().EndWith($"/api/v1/interviews/{id}");
        await _factory.WithDbAsync(async db =>
        {
            var interviews = await db.Interviews.AsNoTracking().Where(i => i.ApplicationId == AppC).ToListAsync();
            interviews.Should().ContainSingle().Which.RoundNumber.Should().Be(1);
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == AppC)).Status.Should().Be(ApplicationStatus.INTERVIEW);
        });
    }

    // INT-IT-002
    [Fact]
    public async Task Post_KhiChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/interviews", ScheduleBody(AppC, Tomorrow));
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // INT-IT-003
    [Fact]
    public async Task Post_KhiUngVienGoi_Tra403()
    {
        var response = await (await Client(CandidateCUserId)).PostAsJsonAsync("/api/v1/interviews", ScheduleBody(AppC, Tomorrow));
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.Interviews.CountAsync())).Should().Be(0);
    }

    // INT-IT-004
    [Fact]
    public async Task Post_KhiThoiGianQuaKhu_Tra400ValidationFailed()
    {
        var response = await (await Client(EmployerAUserId)).PostAsJsonAsync("/api/v1/interviews", ScheduleBody(AppC, DateTime.Now.AddDays(-1)));

        await ShouldBeAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        (await ErrorFieldsAsync(response)).Should().Contain("StartTime");
    }

    // INT-IT-005
    [Fact]
    public async Task Post_KhiDonChuaSoTuyen_Tra400()
    {
        await SetApplicationStatusAsync(AppC, ApplicationStatus.APPLIED);

        var response = await (await Client(EmployerAUserId)).PostAsJsonAsync("/api/v1/interviews", ScheduleBody(AppC, Tomorrow));

        await ShouldBeAsync(response, HttpStatusCode.BadRequest, "INTERVIEW_INVALID_APPLICATION_STATUS");
        (await _factory.WithDbAsync(db => db.Interviews.CountAsync())).Should().Be(0);
    }

    // INT-IT-006
    [Fact]
    public async Task Post_KhiNtdCongTyKhac_Tra403()
    {
        var response = await (await Client(EmployerBUserId)).PostAsJsonAsync("/api/v1/interviews", ScheduleBody(AppC, Tomorrow));

        await ShouldBeAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await _factory.WithDbAsync(db => db.Interviews.CountAsync())).Should().Be(0);
    }

    // INT-IT-007
    [Fact]
    public async Task Post_KhiDonKhongTonTai_Tra404()
    {
        var response = await (await Client(EmployerAUserId)).PostAsJsonAsync("/api/v1/interviews", ScheduleBody(99999, Tomorrow));
        await ShouldBeAsync(response, HttpStatusCode.NotFound, "INTERVIEW_NOT_FOUND");
    }

    // INT-IT-008
    [Fact]
    public async Task Post_KhiDungTruongAlias_AnhXaMacDinh()
    {
        var scheduledAt = DateTime.Today.AddDays(2).AddHours(14);

        var response = await (await Client(EmployerAUserId)).PostAsJsonAsync("/api/v1/interviews", new
        {
            applicationId = AppC,
            scheduledAt,
            meetingLink = "https://zoom.us/j/123",
        });

        await ShouldBeAsync(response, HttpStatusCode.Created);
        var interview = await _factory.WithDbAsync(db => db.Interviews.AsNoTracking().SingleAsync(i => i.ApplicationId == AppC));
        interview.StartTime.Should().Be(scheduledAt);
        interview.EndTime.Should().Be(scheduledAt.AddHours(1));
        interview.InterviewType.Should().Be(InterviewType.ONLINE);
        interview.LocationOrLink.Should().Be("https://zoom.us/j/123");
    }

    // ---------------- 4.2 GET /api/v1/interviews/{id} ----------------

    // INT-IT-009
    [Fact]
    public async Task GetById_UngVienCuaLich_Tra200()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_INVITATION);

        var response = await (await Client(CandidateCUserId)).GetAsync($"/api/v1/interviews/{id}");

        await ShouldBeAsync(response, HttpStatusCode.OK);
        var data = (await BodyAsync(response)).GetProperty("data");
        data.GetProperty("id").GetInt32().Should().Be(id);
        data.GetProperty("candidateEmail").GetString().Should().Be($"candidate{CandidateCUserId}@example.com");
    }

    // INT-IT-010
    [Fact]
    public async Task GetById_NtdCongTyKhac_Tra404()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_INVITATION);
        var response = await (await Client(EmployerBUserId)).GetAsync($"/api/v1/interviews/{id}");
        await ShouldBeAsync(response, HttpStatusCode.NotFound, "INTERVIEW_NOT_FOUND");
    }

    // INT-IT-011
    [Fact]
    public async Task GetById_KhongTonTai_Tra404()
    {
        var response = await (await Client(EmployerAUserId)).GetAsync("/api/v1/interviews/99999");
        await ShouldBeAsync(response, HttpStatusCode.NotFound, "INTERVIEW_NOT_FOUND");
    }

    // INT-IT-012
    [Fact]
    public async Task GetById_ChuaDangNhap_Tra401()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_INVITATION);
        var response = await _factory.CreateAnonymousClient().GetAsync($"/api/v1/interviews/{id}");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---------------- 4.3 GET /api/v1/interviews ----------------

    /// <summary>2 lịch công ty A (đơn C), 1 lịch công ty B (đơn 61 của D).</summary>
    private async Task<(int a1, int a2, int b1)> SeedListAsync()
    {
        var a1 = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED, round: 1);
        var a2 = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_INVITATION, round: 2, start: DateTime.Today.AddDays(5));
        await AddApplicationAsync(61, JobB, CandidateDUserId, 2, ApplicationStatus.INTERVIEW);
        var b1 = await AddInterviewAsync(61, InterviewStatus.INTERVIEW_SCHEDULED, interviewerId: 21);
        return (a1, a2, b1);
    }

    private static List<int> Ids(JsonElement data) =>
        data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToList();

    // INT-IT-013
    [Fact]
    public async Task GetAll_Ntd_ChiThayLichCongTyMinh()
    {
        var (a1, a2, b1) = await SeedListAsync();

        var response = await (await Client(EmployerAUserId)).GetAsync("/api/v1/interviews");

        await ShouldBeAsync(response, HttpStatusCode.OK);
        var data = (await BodyAsync(response)).GetProperty("data");
        data.GetProperty("meta").GetProperty("total").GetInt64().Should().Be(2);
        Ids(data).Should().BeEquivalentTo([a1, a2]).And.NotContain(b1);
    }

    // INT-IT-014
    [Fact]
    public async Task GetAll_LocTimKiemVaKepPageSize()
    {
        var (a1, _, _) = await SeedListAsync();
        // Lịch INTERVIEW_SCHEDULED của công ty A nhưng không khớp "dev" (tin Marketing, ứng viên D)
        await _factory.WithDbAsync(async db =>
        {
            db.Jobs.Add(TestDatabaseHelper.NewJob(52, CompanyA, 20, "Marketing Lead"));
            await db.SaveChangesAsync();
        });
        await AddApplicationAsync(62, 52, CandidateDUserId, 2, ApplicationStatus.INTERVIEW);
        var other = await AddInterviewAsync(62, InterviewStatus.INTERVIEW_SCHEDULED);

        var response = await (await Client(EmployerAUserId))
            .GetAsync("/api/v1/interviews?filter[status]=INTERVIEW_SCHEDULED&search=dev&pageSize=500");

        await ShouldBeAsync(response, HttpStatusCode.OK);
        var data = (await BodyAsync(response)).GetProperty("data");
        Ids(data).Should().Equal(a1);
        Ids(data).Should().NotContain(other);
        data.GetProperty("meta").GetProperty("pageSize").GetInt32().Should().Be(100);
    }

    // INT-IT-015
    [Fact]
    public async Task GetAll_UngVien_ChiThayLichCuaMinh()
    {
        var (a1, a2, _) = await SeedListAsync();

        var response = await (await Client(CandidateCUserId)).GetAsync("/api/v1/interviews");

        await ShouldBeAsync(response, HttpStatusCode.OK);
        Ids((await BodyAsync(response)).GetProperty("data")).Should().BeEquivalentTo([a1, a2]);
    }

    // INT-IT-016
    [Fact]
    public async Task GetAll_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/interviews");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // INT-IT-017
    [Fact]
    public async Task GetAll_KhongCoQuyen_Tra403()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.EnsureRoleWithPermissionsAsync(db, NoInterviewRole, 5, "jobs:view");
            await TestDatabaseHelper.CreateUserAsync(db, 40, "no.interview@example.com", NoInterviewRole);
        });

        var response = await (await Client(40)).GetAsync("/api/v1/interviews");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ---------------- 4.4 PATCH /{id}/respond ----------------

    // INT-IT-018
    [Fact]
    public async Task Respond_ChapNhan_Tra200VaCapNhatTrangThai()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_INVITATION);

        var response = await (await Client(CandidateCUserId)).PatchAsJsonAsync($"/api/v1/interviews/{id}/respond", new { accept = true });

        await ShouldBeAsync(response, HttpStatusCode.OK);
        (await BodyAsync(response)).GetProperty("data").GetBoolean().Should().BeTrue();
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.INTERVIEW_SCHEDULED);
    }

    // INT-IT-019
    [Fact]
    public async Task Respond_TuChoiThieuLyDo_Tra400()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_INVITATION);

        var response = await (await Client(CandidateCUserId)).PatchAsJsonAsync($"/api/v1/interviews/{id}/respond", new { accept = false });

        await ShouldBeAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        (await ErrorFieldsAsync(response)).Should().Contain("Reason");
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.INTERVIEW_INVITATION);
    }

    // INT-IT-020
    [Fact]
    public async Task Respond_UngVienKhac_Tra403()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_INVITATION);

        var response = await (await Client(CandidateDUserId)).PatchAsJsonAsync($"/api/v1/interviews/{id}/respond", new { accept = true });

        await ShouldBeAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.INTERVIEW_INVITATION);
    }

    // INT-IT-021
    [Fact]
    public async Task Respond_LoiMoiKhongConCho_Tra400()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await (await Client(CandidateCUserId)).PatchAsJsonAsync($"/api/v1/interviews/{id}/respond", new { accept = true });
        await ShouldBeAsync(response, HttpStatusCode.BadRequest, "INTERVIEW_INVALID_APPLICATION_STATUS");
    }

    // INT-IT-022
    [Fact]
    public async Task Respond_KhongTonTai_Tra404()
    {
        var response = await (await Client(CandidateCUserId)).PatchAsJsonAsync("/api/v1/interviews/99999/respond", new { accept = true });
        await ShouldBeAsync(response, HttpStatusCode.NotFound, "INTERVIEW_NOT_FOUND");
    }

    // ---------------- 4.5 PATCH /{id}/cancel ----------------

    // INT-IT-023
    [Fact]
    public async Task Cancel_KhiHopLe_Tra200()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);

        var response = await (await Client(EmployerAUserId)).PatchAsync($"/api/v1/interviews/{id}/cancel", null);

        await ShouldBeAsync(response, HttpStatusCode.OK);
        (await BodyAsync(response)).GetProperty("data").GetBoolean().Should().BeTrue();
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.CANCELLED);
    }

    // INT-IT-024
    [Fact]
    public async Task Cancel_LichDaHoanTat_Tra400()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_COMPLETED);
        var response = await (await Client(EmployerAUserId)).PatchAsync($"/api/v1/interviews/{id}/cancel", null);
        await ShouldBeAsync(response, HttpStatusCode.BadRequest, "INTERVIEW_INVALID_APPLICATION_STATUS");
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.INTERVIEW_COMPLETED);
    }

    // INT-IT-025
    [Fact]
    public async Task Cancel_NtdCongTyKhac_Tra403()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await (await Client(EmployerBUserId)).PatchAsync($"/api/v1/interviews/{id}/cancel", null);
        await ShouldBeAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.INTERVIEW_SCHEDULED);
    }

    // INT-IT-026
    [Fact]
    public async Task Cancel_UngVienGoi_Tra403()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await (await Client(CandidateCUserId)).PatchAsync($"/api/v1/interviews/{id}/cancel", null);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.INTERVIEW_SCHEDULED);
    }

    // INT-IT-027
    [Fact]
    public async Task Cancel_KhongTonTai_Tra404()
    {
        var response = await (await Client(EmployerAUserId)).PatchAsync("/api/v1/interviews/99999/cancel", null);
        await ShouldBeAsync(response, HttpStatusCode.NotFound, "INTERVIEW_NOT_FOUND");
    }

    // ---------------- 4.6 PATCH|PUT /{id}/status ----------------

    // INT-IT-028
    [Fact]
    public async Task UpdateStatus_PatchNtdHoanTat_Tra200()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);

        var response = await (await Client(EmployerAUserId)).PatchAsJsonAsync($"/api/v1/interviews/{id}/status",
            new { status = "COMPLETED", reason = "Đúng giờ" });

        await ShouldBeAsync(response, HttpStatusCode.OK);
        var interview = await GetInterviewAsync(id);
        interview.Status.Should().Be(InterviewStatus.INTERVIEW_COMPLETED);
        interview.Notes.Should().Contain("[Ghi chú] Đúng giờ");
    }

    // INT-IT-029
    [Fact]
    public async Task UpdateStatus_PutUngVienXacNhan_Tra200()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_INVITATION);

        var response = await (await Client(CandidateCUserId)).PutAsJsonAsync($"/api/v1/interviews/{id}/status", new { status = "ACCEPTED" });

        await ShouldBeAsync(response, HttpStatusCode.OK);
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.INTERVIEW_SCHEDULED);
    }

    // INT-IT-030
    [Fact]
    public async Task UpdateStatus_UngVienGuiCancelled_Tra400()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_INVITATION);
        var response = await (await Client(CandidateCUserId)).PatchAsJsonAsync($"/api/v1/interviews/{id}/status", new { status = "CANCELLED" });
        await ShouldBeAsync(response, HttpStatusCode.BadRequest, "INVALID_STATUS");
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.INTERVIEW_INVITATION);
    }

    // INT-IT-031
    [Fact]
    public async Task UpdateStatus_UngVienMoLaiLichDaHuy_Tra400()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.CANCELLED);
        var response = await (await Client(CandidateCUserId)).PatchAsJsonAsync($"/api/v1/interviews/{id}/status", new { status = "ACCEPTED" });
        await ShouldBeAsync(response, HttpStatusCode.BadRequest, "INTERVIEW_NOT_PENDING");
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.CANCELLED);
    }

    // INT-IT-032
    [Fact]
    public async Task UpdateStatus_NtdCongTyKhac_Tra403()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await (await Client(EmployerBUserId)).PatchAsJsonAsync($"/api/v1/interviews/{id}/status", new { status = "COMPLETED" });
        await ShouldBeAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await GetInterviewAsync(id)).Status.Should().Be(InterviewStatus.INTERVIEW_SCHEDULED);
    }

    // INT-IT-033
    [Fact]
    public async Task UpdateStatus_TrangThaiLa_Tra400()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await (await Client(EmployerAUserId)).PatchAsJsonAsync($"/api/v1/interviews/{id}/status", new { status = "FOO" });
        await ShouldBeAsync(response, HttpStatusCode.BadRequest, "INVALID_STATUS");
    }

    // INT-IT-034
    [Fact]
    public async Task UpdateStatus_ChuaDangNhap_Tra401()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await _factory.CreateAnonymousClient().PatchAsJsonAsync($"/api/v1/interviews/{id}/status", new { status = "COMPLETED" });
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---------------- 4.7 POST /{id}/evaluations ----------------

    // INT-IT-035
    [Fact]
    public async Task Evaluate_Pass_Tra200VaChuyenDonOffer()
    {
        await SetApplicationStatusAsync(AppC, ApplicationStatus.INTERVIEW);
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);

        var response = await (await Client(EmployerAUserId)).PostAsJsonAsync($"/api/v1/interviews/{id}/evaluations", EvaluationBody("PASS"));

        await ShouldBeAsync(response, HttpStatusCode.OK);
        var data = (await BodyAsync(response)).GetProperty("data");
        data.GetProperty("overallScore").GetDecimal().Should().Be(8.0m);
        data.GetProperty("result").GetString().Should().Be("PASS");
        await _factory.WithDbAsync(async db =>
        {
            (await db.InterviewEvaluations.AsNoTracking().CountAsync(e => e.InterviewId == id)).Should().Be(1);
            (await db.Interviews.AsNoTracking().SingleAsync(i => i.Id == id)).Status.Should().Be(InterviewStatus.INTERVIEW_COMPLETED);
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == AppC)).Status.Should().Be(ApplicationStatus.OFFER);
            (await db.Notifications.AsNoTracking().CountAsync(n => n.UserId == CandidateCUserId)).Should().Be(1);
        });
    }

    // INT-IT-036
    [Fact]
    public async Task Evaluate_KetQuaKhongHopLe_Tra400()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await (await Client(EmployerAUserId)).PostAsJsonAsync($"/api/v1/interviews/{id}/evaluations", EvaluationBody("MAYBE"));
        await ShouldBeAsync(response, HttpStatusCode.BadRequest, "INVALID_RESULT");
        (await _factory.WithDbAsync(db => db.InterviewEvaluations.CountAsync())).Should().Be(0);
    }

    // INT-IT-037
    [Fact]
    public async Task Evaluate_NtdCongTyKhac_Tra403()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await (await Client(EmployerBUserId)).PostAsJsonAsync($"/api/v1/interviews/{id}/evaluations", EvaluationBody("PASS"));
        await ShouldBeAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await _factory.WithDbAsync(db => db.InterviewEvaluations.CountAsync())).Should().Be(0);
    }

    // INT-IT-038
    [Fact]
    public async Task Evaluate_UngVienGoi_Tra403()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await (await Client(CandidateCUserId)).PostAsJsonAsync($"/api/v1/interviews/{id}/evaluations", EvaluationBody("PASS"));
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // INT-IT-039
    [Fact]
    public async Task Evaluate_KhongTonTai_Tra404()
    {
        var response = await (await Client(EmployerAUserId)).PostAsJsonAsync("/api/v1/interviews/99999/evaluations", EvaluationBody("PASS"));
        await ShouldBeAsync(response, HttpStatusCode.NotFound, "INTERVIEW_NOT_FOUND");
    }

    // ---------------- 4.8 GET /{id}/evaluations ----------------

    private async Task<(int interviewId, int olderId, int newerId)> SeedEvaluationsAsync()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_COMPLETED);
        var ids = await _factory.WithDbAsync(async db =>
        {
            var older = new InterviewEvaluation { InterviewId = id, OverallScore = 6, Result = EvaluationResult.NEXT_ROUND, Comments = "Vòng 1" };
            var newer = new InterviewEvaluation { InterviewId = id, OverallScore = 8, Result = EvaluationResult.PASS, Comments = "Vòng 2" };
            db.InterviewEvaluations.AddRange(older, newer);
            await db.SaveChangesAsync();
            // Đặt CreatedAt trực tiếp (bỏ qua SaveChanges có thể ghi đè)
            await db.InterviewEvaluations.Where(e => e.Id == older.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.CreatedAt, DateTime.Now.AddDays(-2)));
            await db.InterviewEvaluations.Where(e => e.Id == newer.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.CreatedAt, DateTime.Now.AddDays(-1)));
            return (older.Id, newer.Id);
        });
        return (id, ids.Item1, ids.Item2);
    }

    // INT-IT-040
    [Fact]
    public async Task GetEvaluations_Ntd_Tra200MoiNhatTruoc()
    {
        var (id, olderId, newerId) = await SeedEvaluationsAsync();

        var response = await (await Client(EmployerAUserId)).GetAsync($"/api/v1/interviews/{id}/evaluations");

        await ShouldBeAsync(response, HttpStatusCode.OK);
        var data = (await BodyAsync(response)).GetProperty("data");
        data.EnumerateArray().Select(e => e.GetProperty("id").GetInt32()).Should().Equal(newerId, olderId);
    }

    // INT-IT-041
    [Fact]
    public async Task GetEvaluations_UngVien_Tra403()
    {
        var (id, _, _) = await SeedEvaluationsAsync();
        var response = await (await Client(CandidateCUserId)).GetAsync($"/api/v1/interviews/{id}/evaluations");
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // INT-IT-042
    [Fact]
    public async Task GetEvaluations_NtdCongTyKhac_TraRong()
    {
        var (id, _, _) = await SeedEvaluationsAsync();
        var response = await (await Client(EmployerBUserId)).GetAsync($"/api/v1/interviews/{id}/evaluations");
        await ShouldBeAsync(response, HttpStatusCode.OK);
        (await BodyAsync(response)).GetProperty("data").GetArrayLength().Should().Be(0);
    }

    // INT-IT-043
    [Fact]
    public async Task GetEvaluations_ChuaDangNhap_Tra401()
    {
        var (id, _, _) = await SeedEvaluationsAsync();
        var response = await _factory.CreateAnonymousClient().GetAsync($"/api/v1/interviews/{id}/evaluations");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---------------- 4.9 GET /{id}/calendar.ics ----------------

    private async Task<string> GetIcsUrlAsync(int interviewId)
    {
        var response = await (await Client(CandidateCUserId)).GetAsync($"/api/v1/interviews/{interviewId}/calendar-sync");
        await ShouldBeAsync(response, HttpStatusCode.OK);
        return (await BodyAsync(response)).GetProperty("data").GetProperty("icsUrl").GetString()!;
    }

    // INT-IT-044
    [Fact]
    public async Task Ics_TokenHopLe_Tra200FileLich()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var icsUrl = await GetIcsUrlAsync(id);

        var response = await _factory.CreateAnonymousClient().GetAsync(icsUrl);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/calendar");
        response.Content.Headers.ContentType.CharSet.Should().Be("utf-8");
        response.Content.Headers.ContentDisposition!.FileName!.Trim('"').Should().Be($"Lich_phong_van_{id}.ics");
        (await response.Content.ReadAsStringAsync()).Should().StartWith("BEGIN:VCALENDAR");
    }

    // INT-IT-045
    [Fact]
    public async Task Ics_ThieuToken_Tra404()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await _factory.CreateAnonymousClient().GetAsync($"/api/v1/interviews/{id}/calendar.ics");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // INT-IT-046
    [Fact]
    public async Task Ics_TokenCuaLichKhac_Tra404()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var otherId = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_INVITATION, round: 2);
        var icsUrl = await GetIcsUrlAsync(id);
        var token = icsUrl[(icsUrl.IndexOf("token=", StringComparison.Ordinal) + "token=".Length)..];

        var response = await _factory.CreateAnonymousClient().GetAsync($"/api/v1/interviews/{otherId}/calendar.ics?token={token}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // INT-IT-047
    [Fact]
    public async Task Ics_LichDaXoa_Tra404()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var icsUrl = await GetIcsUrlAsync(id);
        await _factory.WithDbAsync(db => db.Interviews.IgnoreQueryFilters().Where(i => i.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.DeletedAt, DateTime.Now)));

        var response = await _factory.CreateAnonymousClient().GetAsync(icsUrl);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ---------------- 4.10 GET /{id}/calendar-sync ----------------

    // INT-IT-048
    [Fact]
    public async Task CalendarSync_UngVien_Tra200()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);

        var response = await (await Client(CandidateCUserId)).GetAsync($"/api/v1/interviews/{id}/calendar-sync");

        await ShouldBeAsync(response, HttpStatusCode.OK);
        var data = (await BodyAsync(response)).GetProperty("data");
        data.GetProperty("googleCalendarUrl").GetString().Should().StartWith("https://calendar.google.com/calendar/render?action=TEMPLATE");
        data.GetProperty("icsUrl").GetString().Should().Contain("token=");
    }

    // INT-IT-049
    [Fact]
    public async Task CalendarSync_NguoiKhongLienQuan_Tra404()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await (await Client(CandidateDUserId)).GetAsync($"/api/v1/interviews/{id}/calendar-sync");
        await ShouldBeAsync(response, HttpStatusCode.NotFound, "INTERVIEW_NOT_FOUND");
    }

    // INT-IT-050
    [Fact]
    public async Task CalendarSync_ChuaDangNhap_Tra401()
    {
        var id = await AddInterviewAsync(AppC, InterviewStatus.INTERVIEW_SCHEDULED);
        var response = await _factory.CreateAnonymousClient().GetAsync($"/api/v1/interviews/{id}/calendar-sync");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
