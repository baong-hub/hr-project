using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.SavedJobs.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.SavedJobs;

/// <summary>POST /api/v1/jobs/{id}/save và GET /api/v1/jobs/saved — các ca bổ sung (SAVE-IT-002..016).</summary>
[Collection(IntegrationTestCollection.Name)]
public class SavedJobsEndpointsIntegrationTests : IAsyncLifetime
{
    private const int CandidateA = 801;
    private const int CandidateB = 802;
    private const int EmployerUserId = 803;
    private const int AdminId = 804;
    private const int CompanyId = 100;

    private readonly HrApiFactory _factory;

    public SavedJobsEndpointsIntegrationTests(HrApiFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateA, "Ứng viên A");
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateB, "Ứng viên B");
            await TestDatabaseHelper.CreateCompanyAsync(db, CompanyId, "Công ty Lưu tin");
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, EmployerUserId, CompanyId);
            await TestDatabaseHelper.CreateUserAsync(db, AdminId, "admin804@example.com", TestRoles.SuperAdmin);
            for (var i = 1; i <= 3; i++)
                db.Jobs.Add(TestDatabaseHelper.NewJob(i, CompanyId, EmployerUserId, $"Tin {i}"));
            await db.SaveChangesAsync();
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task<int> SavedCountAsync(int? candidateId = null) => _factory.WithDbAsync(db =>
        db.SavedJobs.CountAsync(s => candidateId == null || s.CandidateId == candidateId));

    private Task SaveAsync(int candidateId, int jobId, DateTime savedAt) => _factory.WithDbAsync(async db =>
    {
        db.SavedJobs.Add(new SavedJob { CandidateId = candidateId, JobId = jobId, SavedAt = savedAt });
        await db.SaveChangesAsync();
    });

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())?.Error?.Code;

    // SAVE-IT-002
    [Fact]
    public async Task ToggleSave_UngVien_LuuThanhCong()
    {
        var response = await (await _factory.CreateClientForUserAsync(CandidateA)).PostAsync("/api/v1/jobs/1/save", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<SaveToggleResultDto>>();
        body!.Data.Should().Be(new SaveToggleResultDto(1, true));
        (await SavedCountAsync(CandidateA)).Should().Be(1);
    }

    // SAVE-IT-003
    [Fact]
    public async Task ToggleSave_DaLuu_BoLuu()
    {
        await SaveAsync(CandidateA, 1, DateTime.Now);

        var response = await (await _factory.CreateClientForUserAsync(CandidateA)).PostAsync("/api/v1/jobs/1/save", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<SaveToggleResultDto>>())!.Data!.IsSaved.Should().BeFalse();
        (await SavedCountAsync(CandidateA)).Should().Be(0);
    }

    // SAVE-IT-004
    [Fact]
    public async Task ToggleSave_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsync("/api/v1/jobs/1/save", null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SavedCountAsync()).Should().Be(0);
    }

    // SAVE-IT-005
    [Fact]
    public async Task ToggleSave_NhaTuyenDung_TraVe403()
    {
        var response = await (await _factory.CreateClientForUserAsync(EmployerUserId)).PostAsync("/api/v1/jobs/1/save", null);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SavedCountAsync()).Should().Be(0);
    }

    // SAVE-IT-006 (middleware trả mã chung FORBIDDEN cho mọi ForbiddenException)
    [Fact]
    public async Task ToggleSave_AdminKhongPhaiUngVien_TraVe403()
    {
        var response = await (await _factory.CreateClientForUserAsync(AdminId)).PostAsync("/api/v1/jobs/1/save", null);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ErrorCodeAsync(response)).Should().Be("FORBIDDEN");
        (await SavedCountAsync()).Should().Be(0);
    }

    // SAVE-IT-007
    [Fact]
    public async Task ToggleSave_TinDaXoaMem_TraVe404()
    {
        await _factory.WithDbAsync(db =>
            db.Jobs.Where(j => j.Id == 1).ExecuteUpdateAsync(s => s.SetProperty(j => j.DeletedAt, DateTime.Now)));

        var response = await (await _factory.CreateClientForUserAsync(CandidateA)).PostAsync("/api/v1/jobs/1/save", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("JOB_NOT_FOUND");
        (await SavedCountAsync()).Should().Be(0);
    }

    // SAVE-IT-008
    [Fact]
    public async Task ToggleSave_IdKhongDuong_TraVe400()
    {
        var response = await (await _factory.CreateClientForUserAsync(CandidateA)).PostAsync("/api/v1/jobs/0/save", null);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        body!.Error!.Code.Should().Be("VALIDATION_FAILED");
        body.Error.Details.Should().Contain(d => d.Field.Equals("JobId", StringComparison.OrdinalIgnoreCase));
    }

    // SAVE-IT-012 (middleware trả mã chung FORBIDDEN cho mọi ForbiddenException)
    [Fact]
    public async Task GetSavedJobs_AdminKhongPhaiUngVien_TraVe403()
    {
        var response = await (await _factory.CreateClientForUserAsync(AdminId)).GetAsync("/api/v1/jobs/saved");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ErrorCodeAsync(response)).Should().Be("FORBIDDEN");
    }

    // SAVE-IT-013
    [Fact]
    public async Task GetSavedJobs_TinBiXoaMem_VanHienThi()
    {
        await SaveAsync(CandidateA, 1, DateTime.Now);
        await _factory.WithDbAsync(db =>
            db.Jobs.Where(j => j.Id == 1).ExecuteUpdateAsync(s => s.SetProperty(j => j.DeletedAt, DateTime.Now)));

        var response = await (await _factory.CreateClientForUserAsync(CandidateA)).GetAsync("/api/v1/jobs/saved");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var item = (await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<SavedJobDto>>>())!.Data!.Items
            .Should().ContainSingle().Subject;
        item.JobId.Should().Be(1);
        item.JobStatus.Should().Be("PUBLISHED");
    }

    // SAVE-IT-014
    [Fact]
    public async Task GetSavedJobs_PhanTrangVaThuTu()
    {
        await SaveAsync(CandidateA, 1, new DateTime(2026, 8, 1, 9, 0, 0));
        await SaveAsync(CandidateA, 2, new DateTime(2026, 8, 3, 9, 0, 0));
        await SaveAsync(CandidateA, 3, new DateTime(2026, 8, 2, 9, 0, 0));
        var client = await _factory.CreateClientForUserAsync(CandidateA);

        var page = (await client.GetFromJsonAsync<ApiResponse<PagedResult<SavedJobDto>>>("/api/v1/jobs/saved?page=1&pageSize=2"))!.Data!;
        var big = (await client.GetFromJsonAsync<ApiResponse<PagedResult<SavedJobDto>>>("/api/v1/jobs/saved?pageSize=500"))!.Data!;

        page.Items.Select(i => i.JobId).Should().Equal(2, 3);
        page.Meta.Total.Should().Be(3);
        big.Meta.PageSize.Should().Be(100);
        big.Items.Should().HaveCount(3);
    }

    // SAVE-IT-015
    [Fact]
    public async Task GetSavedJobs_KhongLoTinCuaUngVienKhac()
    {
        await SaveAsync(CandidateA, 1, DateTime.Now);
        await SaveAsync(CandidateB, 2, DateTime.Now);

        var data = (await (await _factory.CreateClientForUserAsync(CandidateA))
            .GetFromJsonAsync<ApiResponse<PagedResult<SavedJobDto>>>("/api/v1/jobs/saved"))!.Data!;

        data.Items.Select(i => i.JobId).Should().Equal(1);
        data.Meta.Total.Should().Be(1);
    }

    // SAVE-IT-016
    [Fact]
    public async Task ToggleSave_HaiRequestDongThoi_KhongLoi500VaToiDaMotBanGhi()
    {
        var c1 = await _factory.CreateClientForUserAsync(CandidateA);
        var c2 = await _factory.CreateClientForUserAsync(CandidateA);

        var responses = await Task.WhenAll(c1.PostAsync("/api/v1/jobs/1/save", null), c2.PostAsync("/api/v1/jobs/1/save", null));

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK || r.StatusCode == HttpStatusCode.Conflict);
        foreach (var r in responses.Where(r => r.StatusCode == HttpStatusCode.Conflict))
            (await ErrorCodeAsync(r)).Should().Be("DUPLICATE_ENTRY");
        (await SavedCountAsync(CandidateA)).Should().BeLessThanOrEqualTo(1);
    }
}
