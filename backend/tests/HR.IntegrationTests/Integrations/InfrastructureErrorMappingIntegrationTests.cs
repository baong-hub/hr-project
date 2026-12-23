using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using HR.IntegrationTests.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HR.IntegrationTests.Integrations;

/// <summary>
/// Controller chỉ dùng trong test: ghi thẳng xuống MySQL (bỏ qua kiểm tra của handler) hoặc ném lỗi không xác định,
/// để kiểm chứng ExceptionHandlingMiddleware ánh xạ lỗi trên DB thật. Chỉ được nạp vào host phụ của
/// <see cref="InfrastructureErrorMappingIntegrationTests"/> (AddApplicationPart).
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/v1/__intg-tests")]
public class IntgErrorProbeController(ApplicationDbContext db) : ControllerBase
{
    /// <summary>Thêm lại một bản ghi saved_jobs đã tồn tại → MySQL 1062 (DuplicateKeyEntry).</summary>
    [HttpPost("duplicate-saved-job")]
    public async Task<IActionResult> DuplicateSavedJob([FromQuery] int candidateId, [FromQuery] int jobId)
    {
        db.SavedJobs.Add(new SavedJob { CandidateId = candidateId, JobId = jobId, SavedAt = DateTime.Now });
        await db.SaveChangesAsync();
        return Ok();
    }

    /// <summary>Xoá cứng site đang được users.site_id tham chiếu (ON DELETE RESTRICT) → MySQL 1451 (RowIsReferenced2).</summary>
    [HttpDelete("sites/{id:int}")]
    public async Task<IActionResult> DeleteSite(int id)
    {
        var site = await db.Sites.IgnoreQueryFilters().SingleAsync(s => s.Id == id);
        db.Sites.Remove(site);
        await db.SaveChangesAsync();
        return Ok();
    }

    [HttpGet("boom")]
    public IActionResult Boom() =>
        throw new InvalidOperationException("db password=SuperSecret123", new Exception("inner secret detail"));
}

/// <summary>INTG-IT-037..041: ánh xạ lỗi HTTP và xoá cache tin công khai qua API thật.</summary>
[Collection(IntegrationTestCollection.Name)]
public class InfrastructureErrorMappingIntegrationTests : IAsyncLifetime
{
    private const int AdminUserId = 1, EmployerUserId = 10, EmployerId = 100, CompanyId = 100, CandidateUserId = 20, JobId = 50;

    private readonly HrApiFactory _factory;

    public InfrastructureErrorMappingIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, AdminUserId, "admin@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateCompanyAsync(db, CompanyId, "Infra Corp");
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, EmployerId, CompanyId);
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateUserId);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>Host phụ cùng container MySQL, có thêm <see cref="IntgErrorProbeController"/>.</summary>
    private WebApplicationFactory<Program> ProbeFactory(string? environment = null) =>
        _factory.WithWebHostBuilder(builder =>
        {
            if (environment != null) builder.UseEnvironment(environment);
            builder.ConfigureTestServices(services =>
                services.AddControllers().AddApplicationPart(typeof(IntgErrorProbeController).Assembly));
        });

    private static async Task<JsonElement> ReadErrorAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        json.GetProperty("success").GetBoolean().Should().BeFalse();
        return json.GetProperty("error");
    }

    // INTG-IT-037
    [Fact]
    public async Task DbUpdate_TrungKhoa_Tra409DuplicateEntry()
    {
        await _factory.WithDbAsync(async db =>
        {
            db.Jobs.Add(TestDatabaseHelper.NewJob(JobId, CompanyId, EmployerId, "Tin đã lưu"));
            await db.SaveChangesAsync();
            db.SavedJobs.Add(new SavedJob { CandidateId = CandidateUserId, JobId = JobId });
            await db.SaveChangesAsync();
        });
        using var probe = ProbeFactory();

        var response = await probe.CreateClient()
            .PostAsync($"/api/v1/__intg-tests/duplicate-saved-job?candidateId={CandidateUserId}&jobId={JobId}", null);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadErrorAsync(response)).GetProperty("code").GetString().Should().Be("DUPLICATE_ENTRY");
        (await _factory.WithDbAsync(db => db.SavedJobs.CountAsync())).Should().Be(1);
    }

    // INTG-IT-038
    [Fact]
    public async Task DbUpdate_ViPhamKhoaNgoai_Tra409RecordInUse()
    {
        const int siteId = 99, userId = 30;
        await _factory.WithDbAsync(async db =>
        {
            db.Sites.Add(new Site { Id = siteId, Code = "S99", Name = "Chi nhánh 99", CompanyId = TestDatabaseHelper.DefaultCompanyId });
            await db.SaveChangesAsync();
            var user = await TestDatabaseHelper.CreateUserAsync(db, userId, "user30@example.com", TestRoles.Candidate);
            user.SiteId = siteId;
            await db.SaveChangesAsync();
        });
        using var probe = ProbeFactory();

        var response = await probe.CreateClient().DeleteAsync($"/api/v1/__intg-tests/sites/{siteId}");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ReadErrorAsync(response)).GetProperty("code").GetString().Should().Be("RECORD_IN_USE");
        (await _factory.WithDbAsync(db => db.Sites.IgnoreQueryFilters().AnyAsync(s => s.Id == siteId))).Should().BeTrue();
    }

    // INTG-IT-039
    [Fact]
    public async Task LoiHeThong_Production_KhongLoStackTrace()
    {
        using var probe = ProbeFactory("Production");

        var response = await probe.CreateClient().GetAsync("/api/v1/__intg-tests/boom");

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotContain("StackTrace").And.NotContain("\"Exception\"").And.NotContain("SuperSecret123")
            .And.NotContain("inner secret detail");
        var error = JsonDocument.Parse(body).RootElement.GetProperty("error");
        error.GetProperty("code").GetString().Should().Be("SERVER_ERROR");
    }

    // INTG-IT-040
    // [RequirePermission] từ chối ở tầng authorization (403 không có body ApiResponse), nên dùng một endpoint mà handler
    // ném ForbiddenException cho NTD: gửi báo cáo vi phạm (chỉ ứng viên) → đi qua ExceptionHandlingMiddleware.
    [Fact]
    public async Task Forbidden_AcceptLanguageEn_ThongDiepTiengAnh()
    {
        await _factory.WithDbAsync(async db =>
        {
            db.Jobs.Add(TestDatabaseHelper.NewJob(JobId, CompanyId, EmployerId, "Tin bị báo cáo"));
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);
        client.DefaultRequestHeaders.Add("Accept-Language", "en-US,en;q=0.9");

        var response = await client.PostAsJsonAsync("/api/v1/violation-reports", new { targetType = "JOB", targetId = JobId, reason = "Scam" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var error = await ReadErrorAsync(response);
        error.GetProperty("code").GetString().Should().Be("FORBIDDEN");
        error.GetProperty("message").GetString().Should().Be("You do not have permission to perform this action.");
    }

    // INTG-IT-041
    // Tin NTD tạo mới luôn ở PENDING_REVIEW (không công khai), nên "tin mới xuất hiện ở danh sách công khai" được tạo bằng
    // command thuộc HR.Application.Jobs: Admin duyệt (PATCH status = PUBLISHED) một tin đang chờ duyệt.
    [Fact]
    public async Task JobCache_DangTinMoi_DanhSachCongKhaiCapNhatNgay()
    {
        await _factory.WithDbAsync(async db =>
        {
            db.Jobs.Add(TestDatabaseHelper.NewJob(JobId, CompanyId, EmployerId, "Tin vừa được duyệt", JobStatus.PENDING_REVIEW));
            await db.SaveChangesAsync();
        });
        var anonymous = _factory.CreateAnonymousClient();

        var before = await anonymous.GetFromJsonAsync<JsonElement>("/api/v1/jobs?page=1&pageSize=20&source=intg-it-041");
        var admin = await _factory.CreateClientForUserAsync(AdminUserId);
        var publish = await admin.PatchAsJsonAsync($"/api/v1/jobs/{JobId}/status", new { id = JobId, status = "PUBLISHED" });
        var after = await anonymous.GetFromJsonAsync<JsonElement>("/api/v1/jobs?page=1&pageSize=20&source=intg-it-041");

        static int[] Ids(JsonElement json) =>
            json.GetProperty("data").GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToArray();
        Ids(before).Should().NotContain(JobId);
        publish.StatusCode.Should().Be(HttpStatusCode.OK);
        Ids(after).Should().Contain(JobId);
    }
}
