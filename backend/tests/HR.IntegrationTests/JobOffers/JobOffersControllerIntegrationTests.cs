using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.JobOffers;

/// <summary>
/// Endpoint /api/v1/job-offers.
/// Dữ liệu nền: công ty A (100, NTD user 20 / employer 20, tin 50 + 51), công ty B (200, NTD user 30 / employer 30, tin 60);
/// ứng viên A = user 2 (CV 1), ứng viên B = user 3 (CV 2).
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class JobOffersControllerIntegrationTests : IAsyncLifetime
{
    private const int CompanyA = 100, CompanyB = 200;
    private const int EmployerUserId = 20, EmployerA = 20;
    private const int OtherEmployerUserId = 30, EmployerB = 30;
    private const int CandidateUserId = 2, OtherCandidateUserId = 3;
    private const int JobA1 = 50, JobA2 = 51, JobB = 60;

    private readonly HrApiFactory _factory;

    public JobOffersControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCompanyAsync(db, CompanyA, "Offer Corp");
            await TestDatabaseHelper.CreateCompanyAsync(db, CompanyB, "Other Corp");
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: EmployerUserId, employerId: EmployerA, companyId: CompanyA);
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: OtherEmployerUserId, employerId: EmployerB, companyId: CompanyB);
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateUserId, "Lê Văn C");
            await TestDatabaseHelper.CreateCandidateAsync(db, OtherCandidateUserId, "Phạm Văn D");
            db.CandidateCvs.AddRange(
                new CandidateCv { Id = 1, CandidateId = CandidateUserId, CvTitle = "CV A", FileUrl = "http://localhost/cv-a.pdf" },
                new CandidateCv { Id = 2, CandidateId = OtherCandidateUserId, CvTitle = "CV B", FileUrl = "http://localhost/cv-b.pdf" });
            db.Jobs.AddRange(
                TestDatabaseHelper.NewJob(JobA1, CompanyA, EmployerA, "Offer Developer"),
                TestDatabaseHelper.NewJob(JobA2, CompanyA, EmployerA, "Offer Tester"),
                TestDatabaseHelper.NewJob(JobB, CompanyB, EmployerB, "Other Developer"));
            await db.SaveChangesAsync();
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ───────────── Helpers ─────────────

    private Task AddApplicationAsync(int id, int jobId, int candidateId, ApplicationStatus status) => _factory.WithDbAsync(async db =>
    {
        db.Applications.Add(new HR.Domain.Entities.Application
        {
            Id = id, JobId = jobId, CandidateId = candidateId, CandidateCvId = candidateId == CandidateUserId ? 1 : 2, Status = status,
        });
        await db.SaveChangesAsync();
    });

    private Task AddOfferAsync(int id, int applicationId, int jobId, int candidateId, int employerId,
        JobOfferStatus status = JobOfferStatus.PENDING, DateTime? createdAt = null, DateTime? expiryDate = null, string? notes = null) =>
        _factory.WithDbAsync(async db =>
        {
            db.JobOffers.Add(new JobOffer
            {
                Id = id, ApplicationId = applicationId, JobId = jobId, CandidateId = candidateId, CreatedByEmployerId = employerId,
                PositionTitle = "Offer Developer", BasicSalary = 25_000_000, Allowance = 0, ProbationPeriodMonths = 2,
                ProbationSalaryPercentage = 85, StartDate = DateTime.Today.AddDays(30),
                ExpiryDate = expiryDate ?? DateTime.Now.AddDays(7), Status = status, Notes = notes,
                CreatedAt = createdAt ?? DateTime.Now,
            });
            await db.SaveChangesAsync();
        });

    /// <summary>Ứng viên A có đơn 50 (tin A1) ở trạng thái <paramref name="appStatus"/> và offer 90.</summary>
    private async Task SeedOfferAsync(JobOfferStatus status = JobOfferStatus.PENDING, ApplicationStatus appStatus = ApplicationStatus.OFFER,
        DateTime? expiryDate = null, string? notes = null)
    {
        await AddApplicationAsync(50, JobA1, CandidateUserId, appStatus);
        await AddOfferAsync(90, 50, JobA1, CandidateUserId, EmployerA, status, expiryDate: expiryDate, notes: notes);
    }

    private static object CreateBody(int applicationId, decimal basicSalary = 30_000_000, DateTime? expiryDate = null, string? startDate = null) => new
    {
        applicationId,
        positionTitle = "Offer Developer",
        basicSalary,
        allowance = 2_000_000,
        salaryType = "GROSS",
        currency = "VND",
        probationPeriodMonths = 2,
        probationSalaryPercentage = 85,
        startDate = startDate ?? DateTime.Today.AddDays(14).ToString("yyyy-MM-dd"),
        expiryDate = expiryDate ?? DateTime.Now.AddDays(7),
    };

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())?.Error?.Code;

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<JsonElement>>())!.Data;

    /// <summary>Client của một user có thật nhưng không mang quyền nào.</summary>
    /// <summary>
    /// Client của một tài khoản có vai trò KHÔNG có job:apply / job:manage. Quyền được đọc từ DB
    /// (không từ claim), nên phải tạo user thật với vai trò thiếu quyền thay vì xoá claim.
    /// </summary>
    private async Task<HttpClient> ClientWithoutPermissionsAsync(int userId)
    {
        const string noOfferRole = "IT không quyền offer";
        var noPermUserId = 9000 + userId;
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.EnsureRoleWithPermissionsAsync(db, noOfferRole, 5, "jobs:view");
            if (!await db.Users.AnyAsync(u => u.Id == noPermUserId))
                await TestDatabaseHelper.CreateUserAsync(db, noPermUserId, $"no.offer.{noPermUserId}@example.com", noOfferRole);
        });
        return await _factory.CreateClientForUserAsync(noPermUserId);
    }

    private static MultipartFormDataContent FileForm(byte[] content, string fileName, string contentType = "application/pdf")
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", fileName } };
    }

    private static byte[] Pdf(int size)
    {
        var bytes = new byte[size];
        var header = Encoding.ASCII.GetBytes("%PDF-1.4\n");
        Array.Copy(header, bytes, Math.Min(header.Length, size));
        return bytes;
    }

    private static string OffersFolder => Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "offers");

    private static int OfferFileCount() => Directory.Exists(OffersFolder) ? Directory.GetFiles(OffersFolder).Length : 0;

    // ───────────── POST /job-offers ─────────────

    // OFFER-IT-001
    [Fact]
    public async Task CreateOffer_HopLe_Tra201VaDonChuyenOffer()
    {
        await AddApplicationAsync(50, JobA1, CandidateUserId, ApplicationStatus.INTERVIEW);
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsJsonAsync("/api/v1/job-offers", CreateBody(50));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var data = await DataAsync(response);
        data.GetProperty("status").GetString().Should().Be("PENDING");
        data.GetProperty("totalSalary").GetDecimal().Should().Be(32_000_000);
        await _factory.WithDbAsync(async db =>
        {
            (await db.JobOffers.CountAsync()).Should().Be(1);
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == 50)).Status.Should().Be(ApplicationStatus.OFFER);
        });
    }

    // OFFER-IT-002
    [Fact]
    public async Task CreateOffer_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/job-offers", CreateBody(50));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // OFFER-IT-003
    [Fact]
    public async Task CreateOffer_KhongCoJobManage_Tra403()
    {
        await AddApplicationAsync(50, JobA1, CandidateUserId, ApplicationStatus.INTERVIEW);
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.PostAsJsonAsync("/api/v1/job-offers", CreateBody(50));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // OFFER-IT-004
    [Fact]
    public async Task CreateOffer_NtdCongTyKhac_Tra404()
    {
        await AddApplicationAsync(50, JobA1, CandidateUserId, ApplicationStatus.INTERVIEW);
        var other = await _factory.CreateClientForUserAsync(OtherEmployerUserId);

        var response = await other.PostAsJsonAsync("/api/v1/job-offers", CreateBody(50));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("APPLICATION_NOT_FOUND");
        await _factory.WithDbAsync(async db =>
        {
            (await db.JobOffers.CountAsync()).Should().Be(0);
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == 50)).Status.Should().Be(ApplicationStatus.INTERVIEW);
        });
    }

    // OFFER-IT-005
    [Fact]
    public async Task CreateOffer_LuongBang0_Tra400()
    {
        await AddApplicationAsync(50, JobA1, CandidateUserId, ApplicationStatus.INTERVIEW);
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsJsonAsync("/api/v1/job-offers", CreateBody(50, basicSalary: 0));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_SALARY");
    }

    // OFFER-IT-006
    [Fact]
    public async Task CreateOffer_HanPhanHoiQuaKhu_Tra400()
    {
        await AddApplicationAsync(50, JobA1, CandidateUserId, ApplicationStatus.INTERVIEW);
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsJsonAsync("/api/v1/job-offers", CreateBody(50, expiryDate: DateTime.Now.AddDays(-1)));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_EXPIRY_DATE");
    }

    // OFFER-IT-007
    [Fact]
    public async Task CreateOffer_DonDaTuChoi_Tra400()
    {
        await AddApplicationAsync(50, JobA1, CandidateUserId, ApplicationStatus.REJECTED);
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsJsonAsync("/api/v1/job-offers", CreateBody(50));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("APPLICATION_STATUS_FINAL");
    }

    // OFFER-IT-008
    [Fact]
    public async Task CreateOffer_DaCoThuMoiCho_HuyThuMoiCu()
    {
        await SeedOfferAsync();
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsJsonAsync("/api/v1/job-offers", CreateBody(50));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var newId = (await DataAsync(response)).GetProperty("id").GetInt32();
        await _factory.WithDbAsync(async db =>
        {
            (await db.JobOffers.AsNoTracking().SingleAsync(o => o.Id == 90)).Status.Should().Be(JobOfferStatus.CANCELLED);
            (await db.JobOffers.AsNoTracking().SingleAsync(o => o.Id == newId)).Status.Should().Be(JobOfferStatus.PENDING);
        });
    }

    // OFFER-IT-009 [BUG-OFFER-02]
    [Fact]
    public async Task CreateOffer_NgayBatDauHomNay_Tra201()
    {
        await AddApplicationAsync(50, JobA1, CandidateUserId, ApplicationStatus.INTERVIEW);
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsJsonAsync("/api/v1/job-offers", CreateBody(50, startDate: DateTime.Today.ToString("yyyy-MM-dd")));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    // ───────────── POST /job-offers/upload-letter ─────────────

    // OFFER-IT-010
    [Fact]
    public async Task UploadLetter_PdfHopLe_TraFileUrl()
    {
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);
        var content = Pdf(100 * 1024);

        var response = await employer.PostAsync("/api/v1/job-offers/upload-letter", FileForm(content, "offer.pdf"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = await DataAsync(response);
        var fileUrl = data.GetProperty("fileUrl").GetString()!;
        fileUrl.Should().MatchRegex("^/uploads/offers/Offer_[0-9a-f]{32}\\.pdf$");
        data.GetProperty("fileName").GetString().Should().Be("offer.pdf");
        data.GetProperty("fileSizeBytes").GetInt64().Should().Be(content.Length);
        var path = Path.Combine(OffersFolder, Path.GetFileName(fileUrl));
        File.Exists(path).Should().BeTrue();
        File.Delete(path);
    }

    // OFFER-IT-011
    [Fact]
    public async Task UploadLetter_FileRong_Tra400()
    {
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsync("/api/v1/job-offers/upload-letter", FileForm(Array.Empty<byte>(), "offer.pdf"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_FILE");
    }

    // OFFER-IT-012
    [Theory]
    [InlineData("offer.pdf", "application/pdf")]
    [InlineData("offer.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    public async Task UploadLetter_KhongPhaiPdf_Tra400(string fileName, string contentType)
    {
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);
        var png = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };
        var before = OfferFileCount();

        var response = await employer.PostAsync("/api/v1/job-offers/upload-letter", FileForm(png, fileName, contentType));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_FILE_FORMAT");
        OfferFileCount().Should().Be(before);
    }

    // OFFER-IT-013
    [Fact]
    public async Task UploadLetter_Qua10MB_Tra400()
    {
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);
        var before = OfferFileCount();

        var response = await employer.PostAsync("/api/v1/job-offers/upload-letter", FileForm(Pdf(10 * 1024 * 1024 + 1), "big.pdf"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("FILE_TOO_LARGE");
        OfferFileCount().Should().Be(before);
    }

    // OFFER-IT-014
    [Theory]
    [InlineData(true, HttpStatusCode.Forbidden)]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    public async Task UploadLetter_KhongCoQuyen_Tra401Hoac403(bool asCandidate, HttpStatusCode expected)
    {
        var client = asCandidate ? await _factory.CreateClientForUserAsync(CandidateUserId) : _factory.CreateAnonymousClient();

        var response = await client.PostAsync("/api/v1/job-offers/upload-letter", FileForm(Pdf(1024), "offer.pdf"));

        response.StatusCode.Should().Be(expected);
    }

    // ───────────── POST /job-offers/{id}/respond ─────────────

    // OFFER-IT-015
    [Fact]
    public async Task Respond_ChapNhan_Tra200VaDonHired()
    {
        await SeedOfferAsync();
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.PostAsJsonAsync("/api/v1/job-offers/90/respond", new { action = "ACCEPT", signerFullName = "Lê Văn C" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await DataAsync(response)).GetProperty("status").GetString().Should().Be("ACCEPTED");
        await _factory.WithDbAsync(async db =>
        {
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == 50)).Status.Should().Be(ApplicationStatus.HIRED);
            (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == JobA1)).HiredCount.Should().Be(1);
            (await db.LogActivities.AsNoTracking().AnyAsync(l => l.Action == "OFFER_E_SIGNED" && l.EntityId == 90)).Should().BeTrue();
        });
    }

    // OFFER-IT-016
    [Fact]
    public async Task Respond_ThuongLuong_Tra200()
    {
        await SeedOfferAsync();
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.PostAsJsonAsync("/api/v1/job-offers/90/respond",
            new { action = "NEGOTIATE", desiredSalary = 40_000_000, note = "Mong muốn tăng lương" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = await DataAsync(response);
        data.GetProperty("status").GetString().Should().Be("NEGOTIATING");
        data.GetProperty("candidateDesiredSalary").GetDecimal().Should().Be(40_000_000);
    }

    // OFFER-IT-017
    [Fact]
    public async Task Respond_TuChoi_Tra200VaDonRejected()
    {
        await SeedOfferAsync();
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.PostAsJsonAsync("/api/v1/job-offers/90/respond", new { action = "DECLINE", declineReason = "Lương thấp" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await DataAsync(response)).GetProperty("status").GetString().Should().Be("DECLINED");
        await _factory.WithDbAsync(async db =>
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == 50)).Status.Should().Be(ApplicationStatus.REJECTED));
    }

    // OFFER-IT-018
    [Fact]
    public async Task Respond_UngVienKhac_Tra403()
    {
        await SeedOfferAsync();
        var other = await _factory.CreateClientForUserAsync(OtherCandidateUserId);

        var response = await other.PostAsJsonAsync("/api/v1/job-offers/90/respond", new { action = "ACCEPT" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ErrorCodeAsync(response)).Should().Be("FORBIDDEN");
    }

    // OFFER-IT-019
    [Fact]
    public async Task Respond_NtdGoi_Tra403()
    {
        await SeedOfferAsync();
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsJsonAsync("/api/v1/job-offers/90/respond", new { action = "ACCEPT" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        await _factory.WithDbAsync(async db =>
            (await db.JobOffers.AsNoTracking().SingleAsync(o => o.Id == 90)).Status.Should().Be(JobOfferStatus.PENDING));
    }

    // OFFER-IT-020
    [Fact]
    public async Task Respond_KhongTonTai_Tra404()
    {
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.PostAsJsonAsync("/api/v1/job-offers/999999/respond", new { action = "ACCEPT" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("OFFER_NOT_FOUND");
    }

    // OFFER-IT-021
    [Fact]
    public async Task Respond_DaPhanHoi_Tra400()
    {
        await SeedOfferAsync(JobOfferStatus.ACCEPTED, ApplicationStatus.HIRED);
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.PostAsJsonAsync("/api/v1/job-offers/90/respond", new { action = "ACCEPT" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("OFFER_ALREADY_RESOLVED");
    }

    // OFFER-IT-022
    [Fact]
    public async Task Respond_QuaHan_Tra400VaLuuExpired()
    {
        await SeedOfferAsync(expiryDate: DateTime.Today.AddDays(-1));
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.PostAsJsonAsync("/api/v1/job-offers/90/respond", new { action = "ACCEPT" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("OFFER_EXPIRED");
        await _factory.WithDbAsync(async db =>
            (await db.JobOffers.AsNoTracking().SingleAsync(o => o.Id == 90)).Status.Should().Be(JobOfferStatus.EXPIRED));
    }

    // OFFER-IT-023
    [Fact]
    public async Task Respond_HanhDongSai_Tra400()
    {
        await SeedOfferAsync();
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.PostAsJsonAsync("/api/v1/job-offers/90/respond", new { action = "MAYBE" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_ACTION");
    }

    // OFFER-IT-024 [BUG-OFFER-01]
    [Fact]
    public async Task Respond_ChapNhanSauKhiDonBiTuChoi_TraVe400()
    {
        await SeedOfferAsync();
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        // NTD từ chối đơn: các offer đang chờ của đơn bị huỷ
        var reject = await employer.PatchAsJsonAsync("/api/v1/applications/50/status", new { status = "REJECTED" });
        reject.StatusCode.Should().Be(HttpStatusCode.OK);

        var accept = await candidate.PostAsJsonAsync("/api/v1/job-offers/90/respond", new { action = "ACCEPT" });

        accept.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(accept)).Should().Be("OFFER_ALREADY_RESOLVED");
        await _factory.WithDbAsync(async db =>
        {
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == 50)).Status.Should().Be(ApplicationStatus.REJECTED);
            (await db.JobOffers.AsNoTracking().SingleAsync(o => o.Id == 90)).Status.Should().Be(JobOfferStatus.CANCELLED);
        });
    }

    // ───────────── POST /job-offers/{id}/cancel ─────────────

    // OFFER-IT-025
    [Fact]
    public async Task Cancel_HopLe_Tra200VaDonVeInterview()
    {
        await SeedOfferAsync();
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsJsonAsync("/api/v1/job-offers/90/cancel", new { reason = "Đổi ngân sách" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = await DataAsync(response);
        data.GetProperty("status").GetString().Should().Be("CANCELLED");
        data.GetProperty("notes").GetString().Should().Contain("Đổi ngân sách");
        await _factory.WithDbAsync(async db =>
            (await db.Applications.AsNoTracking().SingleAsync(a => a.Id == 50)).Status.Should().Be(ApplicationStatus.INTERVIEW));
    }

    // OFFER-IT-026
    [Fact]
    public async Task Cancel_KhongBody_Tra200()
    {
        await SeedOfferAsync(notes: "Ghi chú gốc");
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsync("/api/v1/job-offers/90/cancel",
            new StringContent("null", Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await DataAsync(response)).GetProperty("notes").GetString().Should().Be("Ghi chú gốc");
    }

    // OFFER-IT-027
    [Fact]
    public async Task Cancel_NtdCongTyKhac_Tra404()
    {
        await SeedOfferAsync();
        var other = await _factory.CreateClientForUserAsync(OtherEmployerUserId);

        var response = await other.PostAsJsonAsync("/api/v1/job-offers/90/cancel", new { reason = "x" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("OFFER_NOT_FOUND");
    }

    // OFFER-IT-028
    [Fact]
    public async Task Cancel_DaChapNhan_Tra400()
    {
        await SeedOfferAsync(JobOfferStatus.ACCEPTED, ApplicationStatus.HIRED);
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.PostAsJsonAsync("/api/v1/job-offers/90/cancel", new { reason = "x" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("CANNOT_CANCEL");
    }

    // OFFER-IT-029
    [Fact]
    public async Task Cancel_UngVienGoi_Tra403()
    {
        await SeedOfferAsync();
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.PostAsJsonAsync("/api/v1/job-offers/90/cancel", new { reason = "x" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ───────────── GET /job-offers/{id} ─────────────

    // OFFER-IT-030
    [Fact]
    public async Task GetById_UngVienChu_Tra200()
    {
        await SeedOfferAsync();
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.GetAsync("/api/v1/job-offers/90");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = await DataAsync(response);
        data.GetProperty("id").GetInt32().Should().Be(90);
        data.GetProperty("companyName").GetString().Should().Be("Offer Corp");
        data.GetProperty("probationSalary").GetDecimal().Should().Be(25_000_000m * 85m / 100m);
    }

    // OFFER-IT-031
    [Fact]
    public async Task GetById_NtdCungCongTy_Tra200()
    {
        await SeedOfferAsync();
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.GetAsync("/api/v1/job-offers/90");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // OFFER-IT-032
    [Theory]
    [InlineData(OtherCandidateUserId)]
    [InlineData(OtherEmployerUserId)]
    public async Task GetById_NguoiNgoai_Tra404(int userId)
    {
        await SeedOfferAsync();
        var client = await _factory.CreateClientForUserAsync(userId);

        var response = await client.GetAsync("/api/v1/job-offers/90");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("OFFER_NOT_FOUND");
    }

    // OFFER-IT-033
    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.Forbidden)]
    public async Task GetById_KhongXacThucHoacKhongQuyen_Tra401Hoac403(bool authenticated, HttpStatusCode expected)
    {
        await SeedOfferAsync();
        var client = authenticated ? await ClientWithoutPermissionsAsync(CandidateUserId) : _factory.CreateAnonymousClient();

        var response = await client.GetAsync("/api/v1/job-offers/90");

        response.StatusCode.Should().Be(expected);
    }

    // ───────────── GET /job-offers/application/{applicationId} ─────────────

    // OFFER-IT-034
    [Fact]
    public async Task GetByApplication_TraThuMoiMoiNhat()
    {
        await SeedOfferAsync(JobOfferStatus.CANCELLED);
        await AddOfferAsync(91, 50, JobA1, CandidateUserId, EmployerA, JobOfferStatus.PENDING, createdAt: DateTime.Now.AddMinutes(5));
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.GetAsync("/api/v1/job-offers/application/50");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await DataAsync(response)).GetProperty("id").GetInt32().Should().Be(91);
    }

    // OFFER-IT-035
    [Fact]
    public async Task GetByApplication_ChuaCoThuMoi_TraNull()
    {
        await AddApplicationAsync(50, JobA1, CandidateUserId, ApplicationStatus.INTERVIEW);
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.GetAsync("/api/v1/job-offers/application/50");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await DataAsync(response)).ValueKind.Should().BeOneOf(JsonValueKind.Null, JsonValueKind.Undefined);
    }

    // OFFER-IT-036
    [Fact]
    public async Task GetByApplication_NguoiNgoai_TraNull()
    {
        await SeedOfferAsync();
        var other = await _factory.CreateClientForUserAsync(OtherEmployerUserId);

        var response = await other.GetAsync("/api/v1/job-offers/application/50");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await DataAsync(response)).ValueKind.Should().BeOneOf(JsonValueKind.Null, JsonValueKind.Undefined);
    }

    // OFFER-IT-037
    [Fact]
    public async Task GetByApplication_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/job-offers/application/50");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── GET /job-offers/employer ─────────────

    /// <summary>Offer 1 (tin A1, PENDING, cũ), 2 (tin A2, ACCEPTED, mới), 3 (tin A1, ACCEPTED, mới nhất) của công ty A; offer 4 của công ty B.</summary>
    private async Task SeedEmployerOffersAsync()
    {
        await AddApplicationAsync(50, JobA1, CandidateUserId, ApplicationStatus.OFFER);
        await AddApplicationAsync(51, JobA2, CandidateUserId, ApplicationStatus.HIRED);
        await AddApplicationAsync(52, JobA1, OtherCandidateUserId, ApplicationStatus.HIRED);
        await AddApplicationAsync(60, JobB, OtherCandidateUserId, ApplicationStatus.OFFER);
        await AddOfferAsync(1, 50, JobA1, CandidateUserId, EmployerA, JobOfferStatus.PENDING, createdAt: DateTime.Now.AddDays(-3));
        await AddOfferAsync(2, 51, JobA2, CandidateUserId, EmployerA, JobOfferStatus.ACCEPTED, createdAt: DateTime.Now.AddDays(-2));
        await AddOfferAsync(3, 52, JobA1, OtherCandidateUserId, EmployerA, JobOfferStatus.ACCEPTED, createdAt: DateTime.Now.AddDays(-1));
        await AddOfferAsync(4, 60, JobB, OtherCandidateUserId, EmployerB, JobOfferStatus.PENDING, createdAt: DateTime.Now);
    }

    private static async Task<int[]> IdsAsync(HttpResponseMessage response) =>
        (await DataAsync(response)).EnumerateArray().Select(e => e.GetProperty("id").GetInt32()).ToArray();

    // OFFER-IT-038
    [Fact]
    public async Task GetEmployerOffers_ChiThayCongTyMinh()
    {
        await SeedEmployerOffersAsync();
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.GetAsync("/api/v1/job-offers/employer");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await IdsAsync(response)).Should().Equal(3, 2, 1);
    }

    // OFFER-IT-039
    [Fact]
    public async Task GetEmployerOffers_LocTheoTinVaTrangThai()
    {
        await SeedEmployerOffersAsync();
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.GetAsync($"/api/v1/job-offers/employer?jobId={JobA1}&status=PENDING");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await IdsAsync(response)).Should().Equal(1);
    }

    // OFFER-IT-040
    [Fact]
    public async Task GetEmployerOffers_TrangThaiSai_Tra400()
    {
        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await employer.GetAsync("/api/v1/job-offers/employer?status=FOO");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // OFFER-IT-041
    [Fact]
    public async Task GetEmployerOffers_UngVienGoi_Tra403()
    {
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.GetAsync("/api/v1/job-offers/employer");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ───────────── GET /job-offers/candidate ─────────────

    // OFFER-IT-042
    [Fact]
    public async Task GetCandidateOffers_ChiThayCuaMinh()
    {
        await SeedEmployerOffersAsync();
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.GetAsync("/api/v1/job-offers/candidate");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await IdsAsync(response)).Should().Equal(2, 1);
    }

    // OFFER-IT-043
    [Fact]
    public async Task GetCandidateOffers_LocTrangThai()
    {
        await SeedEmployerOffersAsync();
        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);

        var response = await candidate.GetAsync("/api/v1/job-offers/candidate?status=ACCEPTED");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await IdsAsync(response)).Should().Equal(2);
    }

    // OFFER-IT-044
    [Theory]
    [InlineData(true, HttpStatusCode.Forbidden)]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    public async Task GetCandidateOffers_KhongQuyen_Tra401Hoac403(bool asEmployer, HttpStatusCode expected)
    {
        var client = asEmployer ? await _factory.CreateClientForUserAsync(EmployerUserId) : _factory.CreateAnonymousClient();

        var response = await client.GetAsync("/api/v1/job-offers/candidate");

        response.StatusCode.Should().Be(expected);
    }
}
