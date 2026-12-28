using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Applications.Commands.SubmitApplication;
using HR.Application.Auth.Commands.RegisterCandidate;
using HR.Application.Auth.Commands.RegisterEmployer;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static HR.IntegrationTests.Authentication.AuthTestSupport;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.IntegrationTests.Common;

/// <summary>
/// BUG-FLOW-01..05 (HTTP → MediatR → MySQL): 5 lỗi nghiệp vụ phát hiện khi lập báo cáo phân tích.
/// Dữ liệu: công ty 100 (NTD user 20 / employer 20) đăng tin 50; ứng viên user 30 có CV 1.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class BusinessFlowFixesIntegrationTests : IAsyncLifetime
{
    private const int AdminId = 1, CompanyId = 100, EmployerUserId = 20, EmployerId = 20, CandidateUserId = 30, JobId = 50, CvId = 1;

    private readonly HrApiFactory _factory;

    public BusinessFlowFixesIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, AdminId, "admin@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateCompanyAsync(db, CompanyId, "Alpha Corp");
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, EmployerId, CompanyId);
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateUserId, "Le Van C");
            db.CandidateCvs.Add(new CandidateCv { Id = CvId, CandidateId = CandidateUserId, CvTitle = "CV C", FileUrl = "http://localhost/c.pdf" });
            db.Jobs.Add(TestDatabaseHelper.NewJob(JobId, CompanyId, EmployerId, "Senior Developer"));
            await db.SaveChangesAsync();
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task<HttpClient> Client(int userId) => _factory.CreateClientForUserAsync(userId);

    private Task<Notification[]> NotificationsOf(int userId) =>
        _factory.WithDbAsync(db => db.Notifications.AsNoTracking().Where(n => n.UserId == userId).ToArrayAsync());

    private Task<int> AddApplicationAsync(ApplicationStatus status) => _factory.WithDbAsync(async db =>
    {
        var app = new ApplicationEntity { Id = 60, JobId = JobId, CandidateId = CandidateUserId, CandidateCvId = CvId, Status = status };
        db.Applications.Add(app);
        await db.SaveChangesAsync();
        return app.Id;
    });

    // ───────────── BUG-FLOW-01: đăng ký gửi email xác thực ─────────────

    [Fact]
    public async Task DangKyUngVien_CapMaXacThucEmail()
    {
        using var client = AnonymousClient(_factory);

        var response = await client.PostAsJsonAsync("/api/v1/auth/register/candidate",
            new RegisterCandidateCommand("flow.uv@example.com", "Password123", "0901234567", "Nguyễn Văn A"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var user = await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == "flow.uv@example.com"));
        user.IsEmailVerified.Should().BeFalse();
        user.EmailVerificationToken.Should().NotBeNullOrEmpty().And.HaveLength(64, "DB lưu SHA-256 (hex) của mã trong thư");
        user.EmailVerificationTokenExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddHours(24), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task DangKyNhaTuyenDung_CapMaXacThucEmail()
    {
        using var client = AnonymousClient(_factory);

        var response = await client.PostAsJsonAsync("/api/v1/auth/register/employer",
            new RegisterEmployerCommand("flow.ntd@example.com", "Password123", "Trần Thị C", "0901234567", "HR", "Gamma JSC"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var user = await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == "flow.ntd@example.com"));
        user.EmailVerificationToken.Should().NotBeNullOrEmpty();
        user.Status.Should().Be(UserStatus.PENDING_APPROVAL);
    }

    // ───────────── BUG-FLOW-02: xác minh doanh nghiệp kích hoạt NTD chờ duyệt ─────────────

    [Fact]
    public async Task AdminXacMinhDoanhNghiep_TaiKhoanNtdChoDuyetChuyenActive()
    {
        await _factory.WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Id == EmployerUserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UserStatus.PENDING_APPROVAL));
            await db.Companies.Where(c => c.Id == CompanyId).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.VerificationStatus, CompanyVerificationStatus.PENDING_VERIFICATION)
                .SetProperty(c => c.IsVerified, false));
        });

        var response = await (await Client(AdminId)).PostAsJsonAsync($"/api/v1/companies/{CompanyId}/verify", new { action = "APPROVE" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == EmployerUserId))).Status
            .Should().Be(UserStatus.ACTIVE);
    }

    // ───────────── BUG-FLOW-03: thông báo cho NTD ─────────────

    [Fact]
    public async Task UngVienNopHoSo_NtdNhanThongBao()
    {
        var response = await (await Client(CandidateUserId)).PostAsJsonAsync("/api/v1/applications", new SubmitApplicationCommand(JobId, CvId, null));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var notifications = await NotificationsOf(EmployerUserId);
        notifications.Should().ContainSingle(n => n.Title == "Hồ sơ ứng tuyển mới"
                                                 && n.Content.Contains("Le Van C") && n.Content.Contains("Senior Developer")
                                                 && n.RedirectUrl == "/employer/applications");
    }

    [Theory]
    [InlineData(true, "Ứng viên đã xác nhận lịch phỏng vấn")]
    [InlineData(false, "Ứng viên đã từ chối lịch phỏng vấn")]
    public async Task UngVienPhanHoiLichPhongVan_NtdNhanThongBao(bool accept, string expectedTitle)
    {
        var appId = await AddApplicationAsync(ApplicationStatus.INTERVIEW);
        var interviewId = await _factory.WithDbAsync(async db =>
        {
            var start = DateTime.Today.AddDays(3).AddHours(9);
            var interview = new Interview
            {
                ApplicationId = appId, InterviewerId = EmployerId, RoundNumber = 1, RoundName = "Vòng 1",
                StartTime = start, EndTime = start.AddHours(1), InterviewType = InterviewType.ONLINE,
                LocationOrLink = "https://meet.example.com/abc", Status = InterviewStatus.INTERVIEW_INVITATION,
            };
            db.Interviews.Add(interview);
            await db.SaveChangesAsync();
            return interview.Id;
        });

        var response = await (await Client(CandidateUserId)).PatchAsJsonAsync($"/api/v1/interviews/{interviewId}/respond",
            new { accept, reason = accept ? null : "Trùng lịch" });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await NotificationsOf(EmployerUserId)).Should().ContainSingle(n => n.Title == expectedTitle && n.Content.Contains("Senior Developer"));
    }

    // ───────────── BUG-FLOW-05: khóa doanh nghiệp + offer hết hạn ─────────────

    [Fact]
    public async Task AdminKhoaDoanhNghiep_TinTamDungVaNtdKhongBatLaiDuoc()
    {
        var admin = await Client(AdminId);

        var suspend = await admin.PostAsJsonAsync($"/api/v1/companies/{CompanyId}/verify", new { action = "SUSPEND" });

        suspend.StatusCode.Should().Be(HttpStatusCode.OK, await suspend.Content.ReadAsStringAsync());
        await _factory.WithDbAsync(async db =>
        {
            (await db.Companies.AsNoTracking().SingleAsync(c => c.Id == CompanyId)).VerificationStatus.Should().Be(CompanyVerificationStatus.SUSPENDED);
            (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == JobId)).Status.Should().Be(JobStatus.PAUSED);
            await db.Jobs.Where(j => j.Id == JobId).ExecuteUpdateAsync(s => s.SetProperty(j => j.ModerationStatus, "APPROVED"));
        });

        var republish = await (await Client(EmployerUserId)).PatchAsJsonAsync($"/api/v1/jobs/{JobId}/status", new { id = JobId, status = "PUBLISHED" });
        republish.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Công ty bị khóa không xuất hiện trong danh sách công khai
        using (var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/companies?pageSize=50"))
        {
            request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
            var list = await (await _factory.CreateAnonymousClient().SendAsync(request)).Content.ReadAsStringAsync();
            list.Should().NotContain("Alpha Corp");
        }

        var reactivate = await admin.PostAsJsonAsync($"/api/v1/companies/{CompanyId}/verify", new { action = "REACTIVATE" });
        reactivate.StatusCode.Should().Be(HttpStatusCode.OK);
        var again = await (await Client(EmployerUserId)).PatchAsJsonAsync($"/api/v1/jobs/{JobId}/status", new { id = JobId, status = "PUBLISHED" });
        again.StatusCode.Should().Be(HttpStatusCode.OK, await again.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TacVuNen_ThuMoiQuaHanChuyenExpiredVaBaoHaiBen()
    {
        var appId = await AddApplicationAsync(ApplicationStatus.OFFER);
        await _factory.WithDbAsync(async db =>
        {
            db.JobOffers.Add(new JobOffer
            {
                Id = 70, ApplicationId = appId, JobId = JobId, CandidateId = CandidateUserId, CreatedByEmployerId = EmployerId,
                PositionTitle = "Senior Developer", BasicSalary = 30_000_000, StartDate = DateTime.Today.AddDays(30),
                ExpiryDate = DateTime.Now.AddHours(-2), IssuedAt = DateTime.Now.AddDays(-7), Status = JobOfferStatus.PENDING,
            });
            await db.SaveChangesAsync();
        });

        using (var scope = _factory.Services.CreateScope())
        {
            var expired = await scope.ServiceProvider.GetRequiredService<IJobOfferExpiryService>().ExpireOverdueOffersAsync();
            expired.Should().Be(1);
        }

        (await _factory.WithDbAsync(db => db.JobOffers.AsNoTracking().SingleAsync(o => o.Id == 70))).Status.Should().Be(JobOfferStatus.EXPIRED);
        (await NotificationsOf(CandidateUserId)).Should().ContainSingle(n => n.Title == "Thư mời nhận việc đã hết hạn");
        (await NotificationsOf(EmployerUserId)).Should().ContainSingle(n => n.Title == "Thư mời nhận việc đã hết hạn");
    }
}
