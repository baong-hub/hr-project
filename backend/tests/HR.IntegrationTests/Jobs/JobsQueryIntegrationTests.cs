using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Jobs.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Xunit;

namespace HR.IntegrationTests.Jobs;

/// <summary>
/// GET /api/v1/jobs, /jobs/facets, /jobs/{id}. Mỗi test dùng query string riêng (pageSize / source) vì
/// ResponseCache 30 giây và cache bảng tin công khai (khoá theo mọi tham số của GetJobsQuery) sống qua các test.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class JobsQueryIntegrationTests : IAsyncLifetime
{
    private const int CompanyA = 100, EmployerUserA = 10, EmployerA = 100;
    private const int CompanyB = 200, EmployerUserB = 20, EmployerB = 200;
    private const int AdminUserId = 1;

    private readonly HrApiFactory _factory;

    public JobsQueryIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private Task SeedTwoCompaniesAsync(params Job[] jobs) => _factory.WithDbAsync(async db =>
    {
        await TestDatabaseHelper.CreateUserAsync(db, AdminUserId, "admin@example.com", TestRoles.SuperAdmin);
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyA, "Cong ty A");
        await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserA, EmployerA, CompanyA);
        await TestDatabaseHelper.CreateCompanyAsync(db, CompanyB, "Cong ty B");
        await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserB, EmployerB, CompanyB);
        db.Jobs.AddRange(jobs);
        await db.SaveChangesAsync();
    });

    private static Job JobA(int id, string title, JobStatus status, DateTime? expiredAt = null) =>
        TestDatabaseHelper.NewJob(id, CompanyA, EmployerA, title, status, expiredAt);

    private static Job JobB(int id, string title, JobStatus status, DateTime? expiredAt = null) =>
        TestDatabaseHelper.NewJob(id, CompanyB, EmployerB, title, status, expiredAt);

    private static async Task<PagedResult<JobDto>> ReadPageAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<JobDto>>>();
        body!.Success.Should().BeTrue();
        return body.Data!;
    }

    private static async Task<JobFacetsDto> ReadFacetsAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<JobFacetsDto>>();
        body!.Success.Should().BeTrue();
        return body.Data!;
    }

    // ---------------- GET /api/v1/jobs ----------------

    // JOB-IT-004
    [Fact]
    public async Task Get_NhaTuyenDung_ChiThayTinCongTyMinhKeCaNhap()
    {
        await SeedTwoCompaniesAsync(
            JobA(1, "Tin nhap cong ty A", JobStatus.DRAFT),
            JobB(2, "Tin cong khai cong ty B", JobStatus.PUBLISHED));
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var page = await ReadPageAsync(await client.GetAsync("/api/v1/jobs?pageSize=50&source=job-it-004"));

        page.Items.Select(j => j.Id).Should().Equal(1);
        page.Items[0].Status.Should().Be("DRAFT");
        page.Meta.Total.Should().Be(1);
    }

    // JOB-IT-005
    [Fact]
    public async Task Get_AdminViewPublic_ChiThayTinCongKhaiConHan()
    {
        await SeedTwoCompaniesAsync(
            JobA(1, "Tin cong khai con han", JobStatus.PUBLISHED),
            JobA(2, "Tin nhap", JobStatus.DRAFT),
            JobB(3, "Tin cho duyet", JobStatus.PENDING_REVIEW),
            JobB(4, "Tin qua han", JobStatus.PUBLISHED, DateTime.Today.AddDays(-1)));
        var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        var page = await ReadPageAsync(await admin.GetAsync("/api/v1/jobs?view=public&pageSize=45&source=job-it-005"));

        page.Items.Select(j => j.Id).Should().Equal(1);

        // Đối chứng: không có view=public thì Admin thấy mọi tin chưa xoá
        var all = await ReadPageAsync(await admin.GetAsync("/api/v1/jobs?pageSize=45&source=job-it-005-all"));
        all.Meta.Total.Should().Be(4);
    }

    // JOB-IT-006
    [Fact]
    public async Task Get_TimKiemCoVaKhongDau_DungCollationMySql()
    {
        var hanoi = JobA(1, "Kỹ sư Tự động hoá – Hà Nội", JobStatus.PUBLISHED);
        var tubo = JobA(2, "Tu bổ công trình", JobStatus.PUBLISHED);
        tubo.City = "Đà Nẵng";
        await SeedTwoCompaniesAsync(hanoi, tubo);
        var guest = _factory.CreateAnonymousClient();

        var khongDau = await ReadPageAsync(await guest.GetAsync("/api/v1/jobs?search=ha%20noi&pageSize=46&source=job-it-006"));
        khongDau.Items.Select(j => j.Id).Should().Equal(1);

        var coDau = await ReadPageAsync(await guest.GetAsync($"/api/v1/jobs?search={Uri.EscapeDataString("Tự")}&pageSize=46&source=job-it-006"));
        coDau.Items.Select(j => j.Id).Should().Equal(1); // "Tu bổ" không khớp "Tự" (phân biệt dấu)
    }

    // JOB-IT-007
    [Fact]
    public async Task Get_SauKhiDongTin_CacheCongKhaiBiXoa()
    {
        await SeedTwoCompaniesAsync(JobA(1, "Tin sap dong", JobStatus.PUBLISHED));
        var guest = _factory.CreateAnonymousClient();

        // Cùng tham số GetJobsQuery (cùng khoá cache handler), khác "source" để không trúng ResponseCache
        var before = await ReadPageAsync(await guest.GetAsync("/api/v1/jobs?pageSize=47&source=job-it-007-a"));
        before.Items.Select(j => j.Id).Should().Contain(1);

        var employer = await _factory.CreateClientForUserAsync(EmployerUserA);
        var close = await employer.PatchAsJsonAsync("/api/v1/jobs/1/status", new { id = 1, status = "CLOSED" });
        close.StatusCode.Should().Be(HttpStatusCode.OK);

        var after = await ReadPageAsync(await guest.GetAsync("/api/v1/jobs?pageSize=47&source=job-it-007-b"));
        after.Items.Select(j => j.Id).Should().NotContain(1);
    }

    // ---------------- GET /api/v1/jobs/facets ----------------

    // JOB-IT-008
    [Fact]
    public async Task Facets_SoDemTinhKhopKetQuaLoc()
    {
        var hn1 = JobA(1, "Tin Ha Noi ma chuan", JobStatus.PUBLISHED);
        hn1.ProvinceCode = "ha-noi";
        var hn2 = JobB(2, "Tin Ha Noi ma cu", JobStatus.PUBLISHED);
        hn2.ProvinceCode = "HN"; // mã cũ phải gộp về "ha-noi"
        var hcm = JobB(3, "Tin Ho Chi Minh", JobStatus.PUBLISHED);
        hcm.ProvinceCode = "ho-chi-minh";
        hcm.City = "Hồ Chí Minh";
        await SeedTwoCompaniesAsync(hn1, hn2, hcm);
        var guest = _factory.CreateAnonymousClient();

        var facets = await ReadFacetsAsync(await guest.GetAsync("/api/v1/jobs/facets?source=job-it-008"));
        var list = await ReadPageAsync(await guest.GetAsync("/api/v1/jobs?provinces=ha-noi&pageSize=48&source=job-it-008"));

        facets.TotalJobs.Should().Be(3);
        facets.Provinces.Should().ContainKey("ha-noi");
        facets.Provinces["ha-noi"].Should().Be(2);
        list.Meta.Total.Should().Be(facets.Provinces["ha-noi"]);
    }

    // JOB-IT-009
    [Fact]
    public async Task Facets_BoLocKhacNhau_KhongDungChungResponseCache()
    {
        var r1 = JobA(1, "Remote 1", JobStatus.PUBLISHED);
        r1.WorkMode = WorkMode.REMOTE;
        var r2 = JobA(2, "Remote 2", JobStatus.PUBLISHED);
        r2.WorkMode = WorkMode.REMOTE;
        var h1 = JobB(3, "Hybrid 1", JobStatus.PUBLISHED);
        h1.WorkMode = WorkMode.HYBRID;
        await SeedTwoCompaniesAsync(r1, r2, h1);
        var guest = _factory.CreateAnonymousClient();

        var remote = await ReadFacetsAsync(await guest.GetAsync("/api/v1/jobs/facets?mode=remote&source=job-it-009"));
        var hybrid = await ReadFacetsAsync(await guest.GetAsync("/api/v1/jobs/facets?mode=hybrid&source=job-it-009"));

        remote.TotalJobs.Should().Be(2);
        hybrid.TotalJobs.Should().Be(1);
    }

    // JOB-IT-010
    [Fact]
    public async Task Facets_ChiCoTinNhapVaQuaHan_TongBang0()
    {
        await SeedTwoCompaniesAsync(
            JobA(1, "Tin nhap", JobStatus.DRAFT),
            JobB(2, "Tin qua han", JobStatus.PUBLISHED, DateTime.Today.AddDays(-2)));

        var facets = await ReadFacetsAsync(await _factory.CreateAnonymousClient().GetAsync("/api/v1/jobs/facets?source=job-it-010"));

        facets.TotalJobs.Should().Be(0);
        facets.Provinces.Values.Sum().Should().Be(0);
    }

    // ---------------- GET /api/v1/jobs/{id} ----------------

    // JOB-IT-011
    [Fact]
    public async Task GetById_KhachXemTinCongKhai_AnDuLieuKiemDuyet()
    {
        var job = JobA(1, "Tin cong khai co rui ro", JobStatus.PUBLISHED);
        job.RiskScore = 50;
        job.ModerationStatus = "PENDING_REVIEW";
        job.FraudWarningFlags = "SUSPICIOUS_SALARY";
        await SeedTwoCompaniesAsync(job);

        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/jobs/1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = (await response.Content.ReadFromJsonAsync<ApiResponse<JobDto>>())!.Data!;
        dto.Id.Should().Be(1);
        dto.RiskScore.Should().Be(0);
        dto.ModerationStatus.Should().Be("APPROVED");
        dto.FraudWarningFlags.Should().BeNull();
    }

    // JOB-IT-012
    [Fact]
    public async Task GetById_KhachXemTinNhap_TraVe404()
    {
        await SeedTwoCompaniesAsync(JobA(1, "Tin nhap", JobStatus.DRAFT));

        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/jobs/1");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("JOB_NOT_FOUND");
    }

    // JOB-IT-013
    [Fact]
    public async Task GetById_IdKhongTonTai_TraVe404()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/jobs/99999");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("JOB_NOT_FOUND");
    }

    // JOB-IT-014
    [Fact]
    public async Task GetById_NhaTuyenDungXemTinNhapCuaCongTy_ThayDuLieuKiemDuyet()
    {
        var job = JobA(1, "Tin nhap co rui ro", JobStatus.DRAFT);
        job.RiskScore = 50;
        job.ModerationStatus = "FLAGGED_RISK";
        job.FraudWarningFlags = "SUSPICIOUS_SALARY";
        await SeedTwoCompaniesAsync(job);
        var client = await _factory.CreateClientForUserAsync(EmployerUserA);

        var response = await client.GetAsync("/api/v1/jobs/1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = (await response.Content.ReadFromJsonAsync<ApiResponse<JobDto>>())!.Data!;
        dto.Status.Should().Be("DRAFT");
        dto.RiskScore.Should().Be(50);
        dto.ModerationStatus.Should().Be("FLAGGED_RISK");
        dto.FraudWarningFlags.Should().Be("SUSPICIOUS_SALARY");
    }
}
