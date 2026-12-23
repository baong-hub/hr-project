using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.LogActivities.Jobs;
using HR.Application.LogActivities.Models;
using HR.Application.LogActivities.Queries.GetLogActivitiesStats;
using HR.Application.LogActivities.Queries.GetUserPresenceTimeline;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HR.IntegrationTests.LogActivities;

/// <summary>
/// Kiểm thử tích hợp nhật ký hoạt động: 4 endpoint GET /api/v1/log-activities[...] (chỉ quản trị có logactivity:view),
/// snapshot bản ghi bằng SQL thô và job dọn log trên MySQL thật.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class LogActivitiesControllerIntegrationTests : IAsyncLifetime
{
    private const int AdminUserId = 9101;
    private const int EmployerUserId = 9102;
    private const int EmployerId = 9102;
    private const int CandidateUserId = 9103;
    private const int VietUserId = 9104;

    private readonly HrApiFactory _factory;

    public LogActivitiesControllerIntegrationTests(HrApiFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, AdminUserId, "log_admin@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, EmployerId, TestDatabaseHelper.DefaultCompanyId);
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateUserId);
            var viet = await TestDatabaseHelper.CreateUserAsync(db, VietUserId, "log_viet@example.com", TestRoles.Candidate);
            viet.FullName = "Nguyễn Văn Tèo";
            await db.SaveChangesAsync();
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task<HttpClient> AdminAsync() => _factory.CreateClientForUserAsync(AdminUserId);

    private Task SeedLogsAsync(params LogActivity[] logs) => _factory.WithDbAsync(async db =>
    {
        db.LogActivities.AddRange(logs);
        await db.SaveChangesAsync();
    });

    private static LogActivity Log(string module, string action, int? entityId, int? userId, DateTime createdAt,
        string? before = null, string? after = null) => new()
    {
        ModuleName = module, Action = action, EntityId = entityId, UserId = userId,
        BeforeValue = before, AfterValue = after, CreatedAt = createdAt, UpdatedAt = createdAt,
    };

    // ===================== GET /log-activities =====================

    // LOG-IT-002
    [Fact]
    public async Task GetLogs_Admin_TraLichSuBanGhi()
    {
        var t = DateTime.Today.AddHours(8);
        await SeedLogsAsync(
            Log("Job", "CREATE", 1, AdminUserId, t, after: "{\"Title\":\"A\"}"),
            Log("Job", "UPDATE", 1, AdminUserId, t.AddHours(1), before: "{\"Title\":\"A\"}", after: "{\"Title\":\"B\"}"),
            Log("Job", "UPDATE", 2, AdminUserId, t.AddHours(2), before: "{\"Title\":\"X\"}", after: "{\"Title\":\"Y\"}"));
        var client = await AdminAsync();

        var response = await client.GetAsync("/api/v1/log-activities?moduleName=Job&entityId=1");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<List<LogActivityDto>>>();
        body!.Success.Should().BeTrue();
        body.Data!.Select(x => x.Action).Should().Equal("UPDATE", "CREATE");
        body.Data[0].Changes.Should().ContainSingle(c => c.Field == "Title" && c.OldValue == "A" && c.NewValue == "B");
        body.Data[1].Changes.Should().ContainSingle(c => c.Field == "Hành động" && c.NewValue == "Tạo mới dữ liệu");
        body.Data[0].CreatedBy.Should().Be("log_admin");
    }

    // LOG-IT-003
    [Fact]
    public async Task GetLogs_ThieuModuleName_TraVe400()
    {
        var client = await AdminAsync();

        var response = await client.GetAsync("/api/v1/log-activities?entityId=1");

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ===================== GET /log-activities/report =====================

    // LOG-IT-004
    [Fact]
    public async Task GetLogReport_LocVaPhanTrang_TraDung()
    {
        var t = DateTime.Today.AddHours(-48);
        var logs = Enumerable.Range(1, 25)
            .Select(i => Log("jobs", i <= 15 ? "UPDATE" : "VIEW", i, AdminUserId, t.AddMinutes(i)))
            .ToArray();
        await SeedLogsAsync(logs);
        var client = await AdminAsync();

        var response = await client.GetAsync("/api/v1/log-activities/report?action=UPDATE&page=2&pageSize=10");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<LogActivityDto>>>();
        body!.Data!.Meta.Page.Should().Be(2);
        body.Data.Meta.PageSize.Should().Be(10);
        body.Data.Meta.Total.Should().Be(15);
        body.Data.Items.Should().HaveCount(5).And.OnlyContain(x => x.Action == "UPDATE");
        body.Data.Items.Select(x => x.EntityId).Should().Equal(5, 4, 3, 2, 1);   // mới nhất trước
    }

    // LOG-IT-005
    [Fact]
    public async Task GetLogReport_TimTheoTenTiengViet_TraDung()
    {
        var t = DateTime.Today.AddHours(-5);
        await SeedLogsAsync(
            Log("jobs", "VIEW", 1, VietUserId, t),
            Log("jobs", "VIEW", 2, AdminUserId, t.AddMinutes(1)));
        var client = await AdminAsync();

        var response = await client.GetAsync("/api/v1/log-activities/report?search=" + Uri.EscapeDataString("nguyễn"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<LogActivityDto>>>();
        body!.Data!.Items.Should().ContainSingle().Which.CreatedBy.Should().Be("Nguyễn Văn Tèo");
    }

    // LOG-IT-006
    [Fact]
    public async Task GetLogReport_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/log-activities/report");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // LOG-IT-007
    [Fact]
    public async Task GetLogReport_NhaTuyenDung_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);

        var response = await client.GetAsync("/api/v1/log-activities/report");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ===================== GET /log-activities/stats =====================

    // LOG-IT-008
    [Fact]
    public async Task GetLogStats_Days7_TraXuHuong7Ngay()
    {
        await SeedLogsAsync(
            Log("leads", "CREATE", 1, AdminUserId, DateTime.Today.AddHours(1)),
            Log("leads", "VIEW", 1, AdminUserId, DateTime.Today.AddDays(-6).AddHours(1)),
            Log("leads", "VIEW", 1, AdminUserId, DateTime.Today.AddDays(-7).AddHours(1)));   // ngoài 7 ngày
        var client = await AdminAsync();

        var response = await client.GetAsync("/api/v1/log-activities/stats?days=7");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<LogActivitiesStatsDto>>();
        body!.Data!.SubsystemTrends.Should().NotBeEmpty().And.OnlyContain(s => s.DailyTrend.Count == 7);
        body.Data.TotalCount.Should().Be(2);
        body.Data.SubsystemTrends.Single(s => s.ModuleName == "leads").DailyTrend.Should().Equal(1, 0, 0, 0, 0, 0, 1);
    }

    // LOG-IT-009
    [Fact]
    public async Task GetLogStats_KhongCoQuyen_TraVe401Hoac403()
    {
        (await _factory.CreateAnonymousClient().GetAsync("/api/v1/log-activities/stats"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var candidate = await _factory.CreateClientForUserAsync(CandidateUserId);
        (await candidate.GetAsync("/api/v1/log-activities/stats"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ===================== GET /log-activities/presence =====================

    // LOG-IT-010
    [Fact]
    public async Task GetPresence_NguoiDungDuocChon_TraDongThoiGian()
    {
        var yesterday = DateTime.Today.AddDays(-1);
        await _factory.WithDbAsync(async db =>
        {
            db.UserPresenceLogs.AddRange(
                new UserPresenceLog { UserId = VietUserId, LoginTime = yesterday.AddHours(8), LogoutTime = yesterday.AddHours(9), TabCount = 2 },
                new UserPresenceLog { UserId = VietUserId, LoginTime = yesterday.AddHours(14), LogoutTime = yesterday.AddHours(14.5), TabCount = 1 },
                new UserPresenceLog { UserId = AdminUserId, LoginTime = yesterday.AddHours(10), LogoutTime = yesterday.AddHours(11), TabCount = 1 });
            await db.SaveChangesAsync();
        });
        var client = await AdminAsync();
        var d = yesterday.ToString("yyyy-MM-dd");

        var response = await client.GetAsync($"/api/v1/log-activities/presence?selectedUserId={VietUserId}&startDate={d}&endDate={d}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<UserPresenceTimelineDto>>();
        body!.Data!.SelectedUserTimeline.Should().HaveCount(2);
        body.Data.SelectedUserTimeline[0].LoginTime.Should().Be(yesterday.AddHours(14));   // mới nhất trước
        body.Data.HourlyMaxTabs.Should().HaveCount(24);
        body.Data.HourlyMaxTabs[8].Should().Be(2);
        body.Data.TotalOnlineHoursToday.Should().Be(1.5);
        body.Data.UserStatuses.Should().Contain(u => u.UserId == VietUserId);
    }

    // LOG-IT-011
    [Fact]
    public async Task GetPresence_KhongCoQuyen_TraVe401Hoac403()
    {
        (await _factory.CreateAnonymousClient().GetAsync("/api/v1/log-activities/presence"))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var employer = await _factory.CreateClientForUserAsync(EmployerUserId);
        (await employer.GetAsync("/api/v1/log-activities/presence"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ===================== Ghi log & dọn log trên MySQL thật =====================

    // LOG-IT-012
    [Fact]
    [Trait("Category", "Slow")]
    public async Task CleanLogs_VuotGioiHan_XoaLogCuNhat()
    {
        const int limit = 500_000;
        const int extra = 10;
        try
        {
            await _factory.WithDbAsync(async db =>
            {
                db.Database.SetCommandTimeout(600);
                // seq = 1..500010; created_at lùi seq giây (đều trong 90 ngày); 10 bản ghi cũ nhất (seq > 500000) gắn module "old"
                await db.Database.ExecuteSqlRawAsync($"""
                    INSERT INTO log_activities (module_name, action, created_at, updated_at)
                    SELECT IF(s.seq > {limit}, 'old', 'keep'), 'VIEW',
                           DATE_SUB(NOW(), INTERVAL s.seq SECOND), NOW()
                    FROM (
                        SELECT a.d + b.d * 10 + c.d * 100 + e.d * 1000 + f.d * 10000 + g.d * 100000 + 1 AS seq
                        FROM (SELECT 0 d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 8 UNION ALL SELECT 9) a
                        CROSS JOIN (SELECT 0 d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 8 UNION ALL SELECT 9) b
                        CROSS JOIN (SELECT 0 d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 8 UNION ALL SELECT 9) c
                        CROSS JOIN (SELECT 0 d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 8 UNION ALL SELECT 9) e
                        CROSS JOIN (SELECT 0 d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL SELECT 5 UNION ALL SELECT 6 UNION ALL SELECT 7 UNION ALL SELECT 8 UNION ALL SELECT 9) f
                        CROSS JOIN (SELECT 0 d UNION ALL SELECT 1 UNION ALL SELECT 2 UNION ALL SELECT 3 UNION ALL SELECT 4 UNION ALL SELECT 5) g
                    ) s
                    WHERE s.seq <= {limit + extra}
                    """);
            });

            await _factory.WithDbAsync(async db =>
            {
                db.Database.SetCommandTimeout(600);
                (await db.LogActivities.CountAsync()).Should().Be(limit + extra);
                await new CleanOldLogActivitiesJob(db).CleanLogsAsync();
            });

            await _factory.WithDbAsync(async db =>
            {
                (await db.LogActivities.CountAsync()).Should().Be(limit);
                (await db.LogActivities.CountAsync(x => x.ModuleName == "old")).Should().Be(0);
            });
        }
        finally
        {
            await _factory.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("TRUNCATE TABLE log_activities"));
        }
    }

    private async Task<string?> SnapshotAsync(string table, int id)
    {
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IActivityLogService>();
        return await service.GetEntitySnapshotAsync(table, id);
    }

    private Task<int> SeedJobAsync() => _factory.WithDbAsync(async db =>
    {
        var job = TestDatabaseHelper.NewJob(9101, TestDatabaseHelper.DefaultCompanyId, EmployerId, "Lập trình viên .NET");
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    });

    // LOG-IT-013
    [Fact]
    public async Task GetEntitySnapshot_BangHopLe_TraJsonBoCotHeThong()
    {
        var jobId = await SeedJobAsync();

        var json = await SnapshotAsync("jobs", jobId);

        json.Should().NotBeNull();
        using var doc = JsonDocument.Parse(json!);
        var props = doc.RootElement.EnumerateObject().Select(p => p.Name.ToLowerInvariant()).ToList();
        doc.RootElement.GetProperty("id").GetInt32().Should().Be(jobId);
        doc.RootElement.GetProperty("title").GetString().Should().Be("Lập trình viên .NET");
        props.Should().Contain("company_id");
        props.Should().NotContain(new[] { "created_at", "updated_at", "deleted_at", "is_active", "created_by", "updated_by" });
    }

    // LOG-IT-014
    [Fact]
    public async Task GetEntitySnapshot_TenBangDocHai_TraNull()
    {
        var jobId = await SeedJobAsync();

        var json = await SnapshotAsync("jobs where 1=1;--", jobId);

        json.Should().BeNull();
        await _factory.WithDbAsync(async db =>
        {
            (await db.Jobs.CountAsync()).Should().Be(1);
            (await db.Jobs.AsNoTracking().SingleAsync()).Title.Should().Be("Lập trình viên .NET");
        });
    }
}
