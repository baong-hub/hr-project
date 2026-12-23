using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Cvs.Commands.UnlockCandidateContact;
using HR.Application.Cvs.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Cvs;

/// <summary>CandidatesController (CV-IT-001 … CV-IT-040, các ca chưa có trong CandidatesControllerIntegrationTests).</summary>
[Collection(IntegrationTestCollection.Name)]
public class CandidatesEndpointsIntegrationTests : IAsyncLifetime
{
    private const string BaseUrl = "/api/v1/candidates";
    private const int CompanyA = 100, CompanyB = 200;
    private const int EmployerA = 20, EmployerB = 30; // userId == employerId
    private const int CandidateC = 2, CandidateD = 3;
    private const int JobA = 10;

    private readonly HrApiFactory _factory;
    private readonly List<string> _uploadedFiles = [];

    public CandidatesEndpointsIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync()
    {
        foreach (var url in _uploadedFiles)
        {
            var path = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path)) File.Delete(path);
        }
        return Task.CompletedTask;
    }

    // ───────────────────────── Helpers ─────────────────────────

    private Task SeedActorsAsync(CandidateVisibilityStatus visibilityC = CandidateVisibilityStatus.PUBLIC) => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyA, "Company A");
        await TestDatabaseHelper.CreateEmployerAsync(db, userId: EmployerA, employerId: EmployerA, companyId: CompanyA);
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyB, "Company B");
        await TestDatabaseHelper.CreateEmployerAsync(db, userId: EmployerB, employerId: EmployerB, companyId: CompanyB);
        await TestDatabaseHelper.CreateCandidateAsync(db, CandidateC, "Candidate C", visibilityC);
        await TestDatabaseHelper.CreateCandidateAsync(db, CandidateD, "Candidate D");
        db.Jobs.Add(TestDatabaseHelper.NewJob(JobA, CompanyA, EmployerA, "Job A"));
        await db.SaveChangesAsync();
    });

    private Task<int> AddCvAsync(int candidateId, string title, bool isDefault = false, DateTime? deletedAt = null, DateTime? createdAt = null) =>
        _factory.WithDbAsync(async db =>
        {
            var cv = new CandidateCv
            {
                CandidateId = candidateId,
                CvTitle = title,
                FileUrl = $"/uploads/cvs/{Guid.NewGuid():N}.pdf",
                IsDefault = isDefault,
                CvType = CvType.UPLOAD,
                DeletedAt = deletedAt,
                CreatedAt = createdAt ?? DateTime.Now,
            };
            db.CandidateCvs.Add(cv);
            await db.SaveChangesAsync();
            return cv.Id;
        });

    private Task<HttpClient> ClientAsync(int userId) => _factory.CreateClientForUserAsync(userId);

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        body!.Success.Should().BeFalse();
        body.Error!.Code.Should().Be(code);
    }

    private static async Task<T> ReadDataAsync<T>(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        response.StatusCode.Should().Be(status);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<T>>();
        body!.Success.Should().BeTrue();
        return body.Data!;
    }

    private static byte[] PdfBytes(int size)
    {
        var bytes = new byte[size];
        Array.Fill(bytes, (byte)' ');
        Encoding.ASCII.GetBytes("%PDF-1.7\n").CopyTo(bytes, 0);
        return bytes;
    }

    private static MultipartFormDataContent CvForm(string title, byte[]? file, string fileName = "cv.pdf")
    {
        var form = new MultipartFormDataContent { { new StringContent(title), "cvTitle" } };
        if (file != null)
        {
            var fileContent = new ByteArrayContent(file);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(fileContent, "file", fileName);
        }
        return form;
    }

    // ───────────────────────── GET /profile ─────────────────────────

    // CV-IT-001
    [Fact]
    public async Task GetProfile_UngVien_Tra200()
    {
        await SeedActorsAsync();
        await _factory.WithDbAsync(async db =>
        {
            var java = new Skill { SkillName = "Java", Category = "Backend" };
            var sql = new Skill { SkillName = "SQL", Category = "Data" };
            db.Skills.AddRange(java, sql);
            await db.SaveChangesAsync();
            db.CandidateSkills.AddRange(
                new CandidateSkill { CandidateId = CandidateC, SkillId = java.Id },
                new CandidateSkill { CandidateId = CandidateC, SkillId = sql.Id });
            await db.SaveChangesAsync();
        });

        var response = await (await ClientAsync(CandidateC)).GetAsync($"{BaseUrl}/profile");

        var dto = await ReadDataAsync<CandidateProfileDto>(response);
        dto.Skills.Should().BeEquivalentTo(["Java", "SQL"]);
        dto.VisibilityStatus.Should().Be("PUBLIC");
    }

    // CV-IT-002
    [Fact]
    public async Task GetProfile_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{BaseUrl}/profile");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // CV-IT-003
    [Fact]
    public async Task GetProfile_Ntd_Tra403()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerA)).GetAsync($"{BaseUrl}/profile");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ───────────────────────── PUT /profile ─────────────────────────

    // CV-IT-004
    [Fact]
    public async Task PutProfile_HopLe_Tra200VaLuuKyNang()
    {
        await SeedActorsAsync(CandidateVisibilityStatus.PRIVATE);

        var response = await (await ClientAsync(CandidateC)).PutAsJsonAsync($"{BaseUrl}/profile",
            new { skills = "C#, SQL", experienceSummary = "3 năm", visibilityStatus = "PUBLIC" });

        (await ReadDataAsync<bool>(response)).Should().BeTrue();
        await _factory.WithDbAsync(async db =>
        {
            var candidate = await db.Candidates.AsNoTracking().SingleAsync(c => c.Id == CandidateC);
            candidate.Objective.Should().Be("3 năm");
            candidate.VisibilityStatus.Should().Be(CandidateVisibilityStatus.PUBLIC);
            var skills = await db.CandidateSkills.Where(cs => cs.CandidateId == CandidateC).Select(cs => cs.Skill.SkillName).ToListAsync();
            skills.Should().BeEquivalentTo(["C#", "SQL"]);
        });
    }

    // CV-IT-005
    [Fact]
    public async Task PutProfile_TrangThaiKhongHopLe_Tra400()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).PutAsJsonAsync($"{BaseUrl}/profile",
            new { skills = "C#", experienceSummary = "3 năm", visibilityStatus = "HIDDEN" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        body!.Error!.Code.Should().Be("VALIDATION_FAILED");
        body.Error.Details!.Select(d => d.Field).Should().Contain("VisibilityStatus");
    }

    // CV-IT-007
    [Fact]
    public async Task PutProfile_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().PutAsJsonAsync($"{BaseUrl}/profile",
            new { skills = "C#", experienceSummary = "", visibilityStatus = "PUBLIC" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────────────────── POST /cvs ─────────────────────────

    // CV-IT-008
    [Fact]
    public async Task PostCv_PdfHopLe_Tra201VaMacDinh()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).PostAsync($"{BaseUrl}/cvs", CvForm("CV chính", PdfBytes(50 * 1024)));

        var dto = await ReadDataAsync<CandidateCvDto>(response, HttpStatusCode.Created);
        _uploadedFiles.Add(dto.FileUrl!);
        dto.IsDefault.Should().BeTrue();
        dto.FileUrl.Should().StartWith("/uploads/cvs/");
        (await _factory.WithDbAsync(db => db.CandidateCvs.CountAsync(c => c.CandidateId == CandidateC && c.Id == dto.Id))).Should().Be(1);
        var path = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "cvs", Path.GetFileName(dto.FileUrl!));
        File.Exists(path).Should().BeTrue();
        new FileInfo(path).Length.Should().Be(50 * 1024);
    }

    // CV-IT-009
    [Fact]
    public async Task PostCv_FileRong_Tra400()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).PostAsync($"{BaseUrl}/cvs", CvForm("CV rỗng", []));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "CV_INVALID_FILE");
        (await _factory.WithDbAsync(db => db.CandidateCvs.CountAsync())).Should().Be(0);
    }

    // CV-IT-010
    [Fact]
    public async Task PostCv_KhongPhaiPdf_Tra400()
    {
        await SeedActorsAsync();
        var client = await ClientAsync(CandidateC);

        var docx = await client.PostAsync($"{BaseUrl}/cvs", CvForm("CV docx", PdfBytes(1024), "cv.docx"));
        var htmlAsPdf = await client.PostAsync($"{BaseUrl}/cvs", CvForm("CV html", Encoding.UTF8.GetBytes("<html>%PDF-1.7</html>"), "cv.pdf"));

        await AssertErrorAsync(docx, HttpStatusCode.BadRequest, "CV_INVALID_FORMAT");
        await AssertErrorAsync(htmlAsPdf, HttpStatusCode.BadRequest, "CV_INVALID_FORMAT");
        (await _factory.WithDbAsync(db => db.CandidateCvs.CountAsync())).Should().Be(0);
    }

    // CV-IT-011
    [Fact]
    public async Task PostCv_Qua5MB_Tra400()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).PostAsync($"{BaseUrl}/cvs", CvForm("CV lớn", PdfBytes(6 * 1024 * 1024)));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "CV_FILE_TOO_LARGE");
        (await _factory.WithDbAsync(db => db.CandidateCvs.CountAsync())).Should().Be(0);
    }

    // CV-IT-012
    [Fact]
    public async Task PostCv_DaCo5Cv_Tra400()
    {
        await SeedActorsAsync();
        for (var i = 1; i <= 5; i++) await AddCvAsync(CandidateC, $"CV {i}", isDefault: i == 1);

        var response = await (await ClientAsync(CandidateC)).PostAsync($"{BaseUrl}/cvs", CvForm("CV thứ 6", PdfBytes(1024)));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "CV_LIMIT_EXCEEDED");
        (await _factory.WithDbAsync(db => db.CandidateCvs.CountAsync(c => c.CandidateId == CandidateC))).Should().Be(5);
    }

    // CV-IT-013
    [Fact]
    public async Task PostCv_ThieuTieuDe_Tra400()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).PostAsync($"{BaseUrl}/cvs", CvForm("", PdfBytes(1024)));

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        (await _factory.WithDbAsync(db => db.CandidateCvs.CountAsync())).Should().Be(0);
    }

    // CV-IT-014
    [Fact]
    public async Task PostCv_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsync($"{BaseUrl}/cvs", CvForm("CV", PdfBytes(1024)));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────────────────── GET /cvs ─────────────────────────

    // CV-IT-015
    [Fact]
    public async Task GetCvs_UngVien_Tra200MacDinhTruoc()
    {
        await SeedActorsAsync();
        var defaultId = await AddCvAsync(CandidateC, "CV mặc định", isDefault: true, createdAt: DateTime.Now.AddDays(-5));
        var otherId = await AddCvAsync(CandidateC, "CV mới", createdAt: DateTime.Now.AddDays(-1));
        await AddCvAsync(CandidateC, "CV đã xoá", deletedAt: DateTime.Now.AddDays(-1));

        var response = await (await ClientAsync(CandidateC)).GetAsync($"{BaseUrl}/cvs");

        var list = await ReadDataAsync<List<CandidateCvDto>>(response);
        list.Select(c => c.Id).Should().Equal(defaultId, otherId);
    }

    // CV-IT-016
    [Fact]
    public async Task GetCvs_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{BaseUrl}/cvs");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // CV-IT-017
    [Fact]
    public async Task GetCvs_Ntd_Tra403()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerA)).GetAsync($"{BaseUrl}/cvs");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ───────────────────────── PATCH /cvs/{id}/main ─────────────────────────

    // CV-IT-020
    [Fact]
    public async Task PatchSetDefaultCv_KhongTonTai_Tra404()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).PatchAsync($"{BaseUrl}/cvs/99999/main", null);

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "CV_NOT_FOUND");
    }

    // CV-IT-021
    [Fact]
    public async Task PatchSetDefaultCv_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().PatchAsync($"{BaseUrl}/cvs/1/main", null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────────────────── DELETE /cvs/{id} ─────────────────────────

    // CV-IT-022
    [Fact]
    public async Task DeleteCv_ChuSoHuu_Tra200XoaMem()
    {
        await SeedActorsAsync();
        var cvId = await AddCvAsync(CandidateC, "CV cũ");

        var response = await (await ClientAsync(CandidateC)).DeleteAsync($"{BaseUrl}/cvs/{cvId}");

        (await ReadDataAsync<bool>(response)).Should().BeTrue();
        var cv = await _factory.WithDbAsync(db => db.CandidateCvs.IgnoreQueryFilters().AsNoTracking().SingleAsync(c => c.Id == cvId));
        cv.DeletedAt.Should().NotBeNull();
        cv.DeletedBy.Should().Be(CandidateC);
    }

    // CV-IT-023 (middleware trả mã chung FORBIDDEN cho mọi ForbiddenException)
    [Fact]
    public async Task DeleteCv_CvNguoiKhac_Tra403()
    {
        await SeedActorsAsync();
        var cvId = await AddCvAsync(CandidateD, "CV của D");

        var response = await (await ClientAsync(CandidateC)).DeleteAsync($"{BaseUrl}/cvs/{cvId}");

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        var cv = await _factory.WithDbAsync(db => db.CandidateCvs.IgnoreQueryFilters().AsNoTracking().SingleAsync(c => c.Id == cvId));
        cv.DeletedAt.Should().BeNull();
    }

    // CV-IT-024
    [Fact]
    public async Task DeleteCv_DangDungChoDon_Tra400()
    {
        await SeedActorsAsync();
        var cvId = await AddCvAsync(CandidateC, "CV đang ứng tuyển", isDefault: true);
        await _factory.WithDbAsync(async db =>
        {
            db.Applications.Add(new HR.Domain.Entities.Application
            {
                JobId = JobA,
                CandidateId = CandidateC,
                CandidateCvId = cvId,
                Status = ApplicationStatus.APPLIED,
                AppliedAt = DateTime.Now,
            });
            await db.SaveChangesAsync();
        });

        var response = await (await ClientAsync(CandidateC)).DeleteAsync($"{BaseUrl}/cvs/{cvId}");

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "CV_IN_USE");
    }

    // CV-IT-025
    [Fact]
    public async Task DeleteCv_KhongTonTai_Tra404()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateC)).DeleteAsync($"{BaseUrl}/cvs/99999");

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "CV_NOT_FOUND");
    }

    // CV-IT-026
    [Fact]
    public async Task DeleteCv_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().DeleteAsync($"{BaseUrl}/cvs/1");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────────────────── GET / (tìm kiếm) ─────────────────────────

    // CV-IT-029
    [Fact]
    public async Task GetCandidates_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync($"{BaseUrl}?search=a");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // CV-IT-030
    [Fact]
    public async Task GetCandidates_ChuaMoKhoa_AnLienHe()
    {
        await SeedActorsAsync();
        await AddCvAsync(CandidateC, "CV C", isDefault: true);

        var response = await (await ClientAsync(EmployerA)).GetAsync($"{BaseUrl}?search=Candidate C");

        var page = await ReadDataAsync<PagedResult<CandidateProfileDto>>(response);
        var item = page.Items.Should().ContainSingle().Subject;
        item.Id.Should().Be(CandidateC);
        item.Email.Should().BeNull();
        item.PhoneNumber.Should().BeNull();
        item.DefaultCvUrl.Should().BeNull();
        item.IsContactUnlocked.Should().BeFalse();
    }

    // CV-IT-031
    [Fact]
    public async Task GetCandidates_LocKyNangVaDiaDiem_TraDungUngVien()
    {
        await SeedActorsAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCandidateAsync(db, 4, "Candidate E");
            var java = new Skill { SkillName = "Java", Category = "Backend" };
            var python = new Skill { SkillName = "Python", Category = "Backend" };
            db.Skills.AddRange(java, python);
            await db.SaveChangesAsync();
            db.CandidateSkills.AddRange(
                new CandidateSkill { CandidateId = CandidateC, SkillId = java.Id },   // Java + Hà Nội -> khớp
                new CandidateSkill { CandidateId = CandidateD, SkillId = java.Id },   // Java + TP HCM
                new CandidateSkill { CandidateId = 4, SkillId = python.Id });         // Python + Hà Nội
            (await db.Users.SingleAsync(u => u.Id == CandidateC)).Address = "Cầu Giấy, Ha Noi";
            (await db.Users.SingleAsync(u => u.Id == CandidateD)).Address = "Quận 1, TP Hồ Chí Minh";
            (await db.Users.SingleAsync(u => u.Id == 4)).Address = "Đống Đa, Hà Nội";
            await db.SaveChangesAsync();
        });

        var response = await (await ClientAsync(EmployerA)).GetAsync($"{BaseUrl}?skill=java&location=ha-noi");

        var page = await ReadDataAsync<PagedResult<CandidateProfileDto>>(response);
        page.Items.Select(i => i.Id).Should().Equal(CandidateC);
        page.Meta.Total.Should().Be(1);
    }

    // ───────────────────────── POST /{id}/invite-job ─────────────────────────

    // CV-IT-032
    [Fact]
    public async Task PostInvite_HopLe_Tra200TaoHoiThoai()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerA)).PostAsJsonAsync($"{BaseUrl}/{CandidateC}/invite-job",
            new { jobId = JobA, message = "Mời bạn ứng tuyển" });

        (await ReadDataAsync<bool>(response)).Should().BeTrue();
        await _factory.WithDbAsync(async db =>
        {
            var convo = await db.Conversations.AsNoTracking().SingleAsync(c => c.CandidateUserId == CandidateC && c.EmployerUserId == EmployerA);
            (await db.ChatMessages.CountAsync(m => m.ConversationId == convo.Id && m.SenderId == EmployerA)).Should().Be(1);
            (await db.Notifications.CountAsync(n => n.UserId == CandidateC && n.NotificationType == NotificationType.JOB_INVITATION)).Should().Be(1);
        });
    }

    // CV-IT-033
    [Fact]
    public async Task PostInvite_UngVienRiengTu_Tra400()
    {
        await SeedActorsAsync(CandidateVisibilityStatus.PRIVATE);

        var response = await (await ClientAsync(EmployerA)).PostAsJsonAsync($"{BaseUrl}/{CandidateC}/invite-job", new { jobId = JobA });

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "CANDIDATE_PRIVATE");
    }

    // CV-IT-034
    [Fact]
    public async Task PostInvite_TinCongTyKhac_Tra404()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerB)).PostAsJsonAsync($"{BaseUrl}/{CandidateC}/invite-job", new { jobId = JobA });

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "JOB_NOT_FOUND");
        (await _factory.WithDbAsync(db => db.Conversations.CountAsync())).Should().Be(0);
    }

    // CV-IT-035
    [Fact]
    public async Task PostInvite_UngVienKhongTonTai_Tra404()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerA)).PostAsJsonAsync($"{BaseUrl}/99999/invite-job", new { jobId = JobA });

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "CANDIDATE_NOT_FOUND");
    }

    // CV-IT-036
    [Fact]
    public async Task PostInvite_UngVien_Tra403()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(CandidateD)).PostAsJsonAsync($"{BaseUrl}/{CandidateC}/invite-job", new { jobId = JobA });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.Conversations.CountAsync())).Should().Be(0);
    }

    // ───────────────────────── POST /{id}/unlock-contact ─────────────────────────

    // CV-IT-037
    [Fact]
    public async Task PostUnlock_LanDau_Tra200VaTruLuot()
    {
        await SeedActorsAsync();

        var response = await (await ClientAsync(EmployerA)).PostAsync($"{BaseUrl}/{CandidateC}/unlock-contact", null);

        var dto = await ReadDataAsync<CandidateContactDto>(response);
        dto.ChargedThisTime.Should().BeTrue();
        dto.Email.Should().Be($"candidate{CandidateC}@example.com");
        (await _factory.WithDbAsync(db => db.CandidateContactUnlocks.CountAsync(u => u.CompanyId == CompanyA && u.CandidateId == CandidateC)))
            .Should().Be(1);
    }

    // CV-IT-038 (middleware trả mã chung FORBIDDEN cho mọi ForbiddenException)
    [Fact]
    public async Task PostUnlock_HetLuot_Tra403()
    {
        await SeedActorsAsync();
        // Gói FREE: 10 lượt/tháng — đã mở khoá 10 ứng viên khác trong tháng này
        await _factory.WithDbAsync(async db =>
        {
            for (var id = 50; id < 60; id++)
            {
                await TestDatabaseHelper.CreateCandidateAsync(db, id);
                db.CandidateContactUnlocks.Add(new CandidateContactUnlock
                {
                    CompanyId = CompanyA, CandidateId = id, UnlockedByUserId = EmployerA, UnlockedAt = DateTime.Now,
                });
            }
            await db.SaveChangesAsync();
        });

        var response = await (await ClientAsync(EmployerA)).PostAsync($"{BaseUrl}/{CandidateC}/unlock-contact", null);

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await _factory.WithDbAsync(db => db.CandidateContactUnlocks.CountAsync(u => u.CandidateId == CandidateC))).Should().Be(0);
    }

    // CV-IT-039
    [Fact]
    public async Task PostUnlock_UngVienRiengTu_Tra404()
    {
        await SeedActorsAsync(CandidateVisibilityStatus.PRIVATE);

        var response = await (await ClientAsync(EmployerA)).PostAsync($"{BaseUrl}/{CandidateC}/unlock-contact", null);

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "CANDIDATE_NOT_FOUND");
    }

    // CV-IT-040
    [Fact]
    public async Task PostUnlock_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsync($"{BaseUrl}/{CandidateC}/unlock-contact", null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
