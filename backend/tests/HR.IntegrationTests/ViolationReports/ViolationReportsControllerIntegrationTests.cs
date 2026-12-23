using System;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.ViolationReports;

/// <summary>Gửi và xử lý báo cáo vi phạm (kiểm thử lại BUG-VIO-01, BUG-VIO-02).</summary>
[Collection(IntegrationTestCollection.Name)]
public class ViolationReportsControllerIntegrationTests : IAsyncLifetime
{
    private const int CandidateUserId = 2;
    private const int EmployerUserId = 20;
    private const int SuperAdminId = 30;

    private readonly HrApiFactory _factory;

    public ViolationReportsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    /// <summary>Công ty 100 (NTD 20) có tin 50; công ty 200 khác; ứng viên 2; Super Admin 30.</summary>
    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Reported Corp");
            await TestDatabaseHelper.CreateCompanyAsync(db, 200, "Other Corp");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: EmployerUserId, employerId: 20, companyId: 100);
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateUserId);
            await TestDatabaseHelper.CreateUserAsync(db, SuperAdminId, "admin30@example.com", TestRoles.SuperAdmin);
            db.Jobs.Add(TestDatabaseHelper.NewJob(50, 100, 20, "Suspicious Job"));
            await db.SaveChangesAsync();
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task<int> CountReportsAsync() => _factory.WithDbAsync(db => db.ViolationReports.CountAsync());

    private Task<int> SeedPendingReportAsync() => _factory.WithDbAsync(async db =>
    {
        var report = new ViolationReport
        {
            ReporterId = CandidateUserId,
            TargetType = ViolationTargetType.JOB,
            TargetId = 50,
            Reason = "Lừa đảo",
            Status = ViolationStatus.PENDING,
        };
        db.ViolationReports.Add(report);
        await db.SaveChangesAsync();
        return report.Id;
    });

    // VIO-IT-005
    [Fact]
    public async Task CreateReport_LyDo200KyTu_LuuDayDu()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateUserId);
        var reason = new string('x', 200);

        var response = await client.PostAsJsonAsync("/api/v1/violation-reports", new { targetType = "JOB", targetId = 50, reason });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        (await _factory.WithDbAsync(db => db.ViolationReports.AsNoTracking().SingleAsync())).Reason.Should().HaveLength(200);
    }

    // VIO-IT-006
    [Fact]
    public async Task CreateReport_NhaTuyenDungGui_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await client.PostAsJsonAsync("/api/v1/violation-reports",
            new { targetType = "COMPANY", targetId = 200, reason = "Doanh nghiệp giả mạo" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var error = (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!;
        error.Code.Should().Be("FORBIDDEN"); // middleware trả mã chung; mã gốc VIOLATION_REPORT_CANDIDATE_ONLY
        error.Message.Should().Contain("Chỉ ứng viên");
        (await CountReportsAsync()).Should().Be(0);
    }

    // VIO-IT-007
    [Fact]
    public async Task CreateReport_AdminGui_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(SuperAdminId);

        var response = await client.PostAsJsonAsync("/api/v1/violation-reports",
            new { targetType = "JOB", targetId = 50, reason = "Tin lừa đảo" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var error = (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!;
        error.Code.Should().Be("FORBIDDEN"); // middleware trả mã chung; mã gốc VIOLATION_REPORT_CANDIDATE_ONLY
        error.Message.Should().Contain("Chỉ ứng viên");
        (await CountReportsAsync()).Should().Be(0);
    }

    // VIO-IT-016
    [Fact]
    public async Task ResolveReport_GhiChu300KyTu_LuuDayDu()
    {
        var reportId = await SeedPendingReportAsync();
        var admin = await _factory.CreateClientForUserAsync(SuperAdminId);
        var resolution = new string('r', 300);

        var response = await admin.PostAsJsonAsync($"/api/v1/violation-reports/{reportId}/resolve",
            new { status = "RESOLVED", resolution, hideTarget = false });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var report = await _factory.WithDbAsync(db => db.ViolationReports.AsNoTracking().SingleAsync(r => r.Id == reportId));
        report.Resolution.Should().HaveLength(300);
        report.Status.Should().Be(ViolationStatus.RESOLVED);
    }

    // VIO-IT-017
    [Fact]
    public async Task ResolveReport_GhiChuQuaDai_TraVe400()
    {
        var reportId = await SeedPendingReportAsync();
        var admin = await _factory.CreateClientForUserAsync(SuperAdminId);

        var response = await admin.PostAsJsonAsync($"/api/v1/violation-reports/{reportId}/resolve",
            new { status = "RESOLVED", resolution = new string('r', 1001), hideTarget = false });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("VALIDATION_FAILED");
        (await _factory.WithDbAsync(db => db.ViolationReports.AsNoTracking().SingleAsync(r => r.Id == reportId)))
            .Status.Should().Be(ViolationStatus.PENDING);
    }

    // ===================== POST /violation-reports =====================

    private static async Task<JsonElement> ReadJsonAsync(System.Net.Http.HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<string?> ErrorCodeAsync(System.Net.Http.HttpResponseMessage response) =>
        (await ReadJsonAsync(response)).GetProperty("error").GetProperty("code").GetString();

    // VIO-IT-001
    [Fact]
    public async Task CreateReport_UngVienBaoCaoTin_TraVe201()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await client.PostAsJsonAsync("/api/v1/violation-reports",
            new { targetType = "JOB", targetId = 50, reason = "Yêu cầu nộp phí" });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        data.GetProperty("status").GetString().Should().Be("PENDING");
        data.GetProperty("targetTitle").GetString().Should().Be("Suspicious Job");
        var saved = await _factory.WithDbAsync(db => db.ViolationReports.AsNoTracking().SingleAsync());
        saved.ReporterId.Should().Be(CandidateUserId);
        saved.TargetId.Should().Be(50);
        saved.Reason.Should().Be("Yêu cầu nộp phí");
    }

    // VIO-IT-002
    [Fact]
    public async Task CreateReport_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/violation-reports",
            new { targetType = "JOB", targetId = 50, reason = "Lừa đảo" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await CountReportsAsync()).Should().Be(0);
    }

    // VIO-IT-003
    [Fact]
    public async Task CreateReport_LyDoRong_TraVe400()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await client.PostAsJsonAsync("/api/v1/violation-reports", new { targetType = "JOB", targetId = 50, reason = "" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = (await ReadJsonAsync(response)).GetProperty("error");
        error.GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
        error.GetProperty("details").EnumerateArray().Select(d => d.GetProperty("field").GetString())
            .Should().Contain(f => f!.Contains("Reason"));
        (await CountReportsAsync()).Should().Be(0);
    }

    // VIO-IT-004
    [Fact]
    public async Task CreateReport_TinKhongTonTai_TraVe404()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await client.PostAsJsonAsync("/api/v1/violation-reports", new { targetType = "JOB", targetId = 999999, reason = "Lừa đảo" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("JOB_NOT_FOUND");
    }

    // ===================== GET /violation-reports =====================

    private Task SeedReportAsync(ViolationStatus status, DateTime createdAt, string reason) => _factory.WithDbAsync(async db =>
    {
        db.ViolationReports.Add(new ViolationReport
        {
            ReporterId = CandidateUserId, TargetType = ViolationTargetType.JOB, TargetId = 50,
            Reason = reason, Status = status, CreatedAt = createdAt,
        });
        await db.SaveChangesAsync();
    });

    // VIO-IT-008
    [Fact]
    public async Task GetReports_Admin_LocTheoTrangThai()
    {
        var t = new DateTime(2026, 12, 1, 8, 0, 0);
        await SeedReportAsync(ViolationStatus.PENDING, t, "Cũ");
        await SeedReportAsync(ViolationStatus.PENDING, t.AddHours(2), "Mới");
        await SeedReportAsync(ViolationStatus.RESOLVED, t.AddHours(1), "Đã xử lý");
        var admin = await _factory.CreateClientForUserAsync(SuperAdminId);

        var response = await admin.GetAsync("/api/v1/violation-reports?status=PENDING&page=1&pageSize=10");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        data.GetProperty("totalCount").GetInt32().Should().Be(2);
        data.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("reason").GetString())
            .Should().Equal("Mới", "Cũ");
    }

    // VIO-IT-009
    [Fact]
    public async Task GetReports_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/violation-reports");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // VIO-IT-010
    [Fact]
    public async Task GetReports_KhongPhaiQuanTri_TraVe403()
    {
        foreach (var userId in new[] { EmployerUserId, CandidateUserId })
        {
            var client = await _factory.CreateClientForUserAsync(userId);

            var response = await client.GetAsync("/api/v1/violation-reports");

            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, $"user {userId} không phải quản trị");
        }
    }

    // VIO-IT-011
    [Fact]
    public async Task GetReports_TrangThaiKhongHopLe_TraVe400()
    {
        var admin = await _factory.CreateClientForUserAsync(SuperAdminId);

        var response = await admin.GetAsync("/api/v1/violation-reports?status=FOO");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ===================== POST /violation-reports/{id}/resolve =====================

    // VIO-IT-012
    [Fact]
    public async Task ResolveReport_AnTin_TinBiDongVaAn()
    {
        var reportId = await SeedPendingReportAsync();
        var admin = await _factory.CreateClientForUserAsync(SuperAdminId);

        var response = await admin.PostAsJsonAsync($"/api/v1/violation-reports/{reportId}/resolve",
            new { status = "RESOLVED", resolution = "Đã gỡ tin", hideTarget = true });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(response)).GetProperty("data").GetBoolean().Should().BeTrue();
        var report = await _factory.WithDbAsync(db => db.ViolationReports.AsNoTracking().SingleAsync(r => r.Id == reportId));
        report.Status.Should().Be(ViolationStatus.RESOLVED);
        report.ResolvedById.Should().Be(SuperAdminId);
        var job = await _factory.WithDbAsync(db => db.Jobs.IgnoreQueryFilters().AsNoTracking().SingleAsync(j => j.Id == 50));
        job.Status.Should().Be(JobStatus.CLOSED);
        job.DeletedAt.Should().NotBeNull();
        (await _factory.CreateAnonymousClient().GetAsync("/api/v1/jobs/50")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // VIO-IT-013
    [Fact]
    public async Task ResolveReport_KhongTonTai_TraVe404()
    {
        var admin = await _factory.CreateClientForUserAsync(SuperAdminId);

        var response = await admin.PostAsJsonAsync("/api/v1/violation-reports/999999/resolve",
            new { status = "RESOLVED", resolution = "x", hideTarget = false });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("REPORT_NOT_FOUND");
    }

    // VIO-IT-014
    [Fact]
    public async Task ResolveReport_NhaTuyenDung_TraVe403()
    {
        var reportId = await SeedPendingReportAsync();
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await client.PostAsJsonAsync($"/api/v1/violation-reports/{reportId}/resolve",
            new { status = "RESOLVED", resolution = "x", hideTarget = true });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.ViolationReports.AsNoTracking().SingleAsync(r => r.Id == reportId)))
            .Status.Should().Be(ViolationStatus.PENDING);
    }

    // VIO-IT-015
    [Fact]
    public async Task ResolveReport_ChuaDangNhap_TraVe401()
    {
        var reportId = await SeedPendingReportAsync();

        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync($"/api/v1/violation-reports/{reportId}/resolve",
            new { status = "RESOLVED", resolution = "x", hideTarget = false });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
