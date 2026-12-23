using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Domain.Entities;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Authorization;

/// <summary>DepartmentsController (/api/v1/departments) — RBAC-IT-037 … RBAC-IT-046.</summary>
[Collection(IntegrationTestCollection.Name)]
public class DepartmentsControllerIntegrationTests : IAsyncLifetime
{
    private const string Base = "/api/v1/departments";
    /// <summary>Vai trò cấp 5 chỉ có organization:view.</summary>
    private const string OrgViewerRole = "IT Xem cơ cấu tổ chức";

    private const int AdminId = 7501, CandidateId = 7502, ViewerId = 7503, ManagerUserId = 7504;

    private readonly HrApiFactory _factory;

    public DepartmentsControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.EnsureRoleWithPermissionsAsync(db, OrgViewerRole, 5, "organization:view");
            await TestDatabaseHelper.CreateUserAsync(db, AdminId, "dept.admin@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateUserAsync(db, CandidateId, "dept.candidate@example.com", TestRoles.Candidate);
            await TestDatabaseHelper.CreateUserAsync(db, ViewerId, "dept.viewer@example.com", OrgViewerRole);
            var manager = await TestDatabaseHelper.CreateUserAsync(db, ManagerUserId, "dept.manager@example.com", TestRoles.Candidate);
            manager.FullName = "Trưởng phòng A";
            await db.SaveChangesAsync();
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status);
        (await ReadJsonAsync(response)).GetProperty("error").GetProperty("code").GetString().Should().Be(code);
    }

    private Task<Department> AddDepartmentAsync(string code, int sortOrder, int? parentId = null, bool deleted = false, int? managerId = null) =>
        _factory.WithDbAsync(async db =>
        {
            var d = new Department
            {
                Code = code, Name = $"Phòng {code}", SortOrder = sortOrder, ParentId = parentId,
                ManagerUserId = managerId, DeletedAt = deleted ? DateTime.Now : null,
            };
            db.Departments.Add(d);
            await db.SaveChangesAsync();
            return d;
        });

    // RBAC-IT-037
    [Fact]
    public async Task LayPhongBan_ChiPhongBanChuaXoa()
    {
        var parent = await AddDepartmentAsync("B", 2, managerId: ManagerUserId);
        var child = await AddDepartmentAsync("A", 1, parentId: parent.Id);
        await AddDepartmentAsync("X", 0, parentId: parent.Id, deleted: true);
        var viewer = await _factory.CreateClientForUserAsync(ViewerId);

        var response = await viewer.GetAsync(Base);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var items = (await ReadJsonAsync(response)).GetProperty("data").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("code").GetString()).Should().Equal("A", "B");
        var b = items[1];
        b.GetProperty("managerName").GetString().Should().Be("Trưởng phòng A");
        b.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("id").GetInt32()).Should().Equal(child.Id);
    }

    // RBAC-IT-038
    [Fact]
    public async Task LayCayPhongBan_TraVeCayLongNhau()
    {
        var root = await AddDepartmentAsync("ROOT", 1);
        var mid = await AddDepartmentAsync("MID", 1, parentId: root.Id);
        var leaf = await AddDepartmentAsync("LEAF", 1, parentId: mid.Id);
        await AddDepartmentAsync("DEL", 2, parentId: mid.Id, deleted: true);
        var viewer = await _factory.CreateClientForUserAsync(ViewerId);

        var response = await viewer.GetAsync($"{Base}/tree");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var roots = (await ReadJsonAsync(response)).GetProperty("data").EnumerateArray().ToList();
        roots.Should().ContainSingle().Which.GetProperty("id").GetInt32().Should().Be(root.Id);
        var mids = roots[0].GetProperty("children").EnumerateArray().ToList();
        mids.Should().ContainSingle().Which.GetProperty("id").GetInt32().Should().Be(mid.Id);
        var leaves = mids[0].GetProperty("children").EnumerateArray().ToList();
        leaves.Should().ContainSingle().Which.GetProperty("id").GetInt32().Should().Be(leaf.Id);
        leaves[0].GetProperty("children").GetArrayLength().Should().Be(0);
    }

    // RBAC-IT-039
    [Fact]
    public async Task XemPhongBan_KhongTonTaiHoacDaXoa_TraVe404()
    {
        var deleted = await AddDepartmentAsync("DEL", 1, deleted: true);
        var viewer = await _factory.CreateClientForUserAsync(ViewerId);

        await AssertErrorAsync(await viewer.GetAsync($"{Base}/99999"), HttpStatusCode.NotFound, "NOT_FOUND");
        await AssertErrorAsync(await viewer.GetAsync($"{Base}/{deleted.Id}"), HttpStatusCode.NotFound, "NOT_FOUND");
    }

    // RBAC-IT-040
    [Fact]
    public async Task PhongBan_KhongDuQuyen_TraVe403Va401()
    {
        var candidate = await _factory.CreateClientForUserAsync(CandidateId);
        var anonymous = _factory.CreateAnonymousClient();

        foreach (var url in new[] { Base, $"{Base}/tree", $"{Base}/1" })
        {
            (await candidate.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Forbidden, url);
            (await anonymous.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, url);
        }
    }

    // RBAC-IT-042
    [Fact]
    public async Task SuaPhongBan_HopLe_TraVe200()
    {
        var dept = await AddDepartmentAsync("HR", 1);
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.PutAsJsonAsync($"{Base}/{dept.Id}",
            new { code = "HR", name = "Nhân sự tổng hợp", sortOrder = 3, isActive = false });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var saved = await _factory.WithDbAsync(db => db.Departments.AsNoTracking().SingleAsync(d => d.Id == dept.Id));
        saved.Name.Should().Be("Nhân sự tổng hợp");
        saved.IsActive.Should().BeFalse();
        saved.SortOrder.Should().Be(3);
    }

    // RBAC-IT-043
    [Fact]
    public async Task SuaPhongBan_KhongTonTai_TraVe404()
    {
        var deleted = await AddDepartmentAsync("DEL", 1, deleted: true);
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var body = new { code = "X", name = "Không tồn tại" };

        await AssertErrorAsync(await admin.PutAsJsonAsync($"{Base}/99999", body), HttpStatusCode.NotFound, "NOT_FOUND");
        await AssertErrorAsync(await admin.PutAsJsonAsync($"{Base}/{deleted.Id}", body), HttpStatusCode.NotFound, "NOT_FOUND");
    }

    // RBAC-IT-044
    [Fact]
    public async Task XoaPhongBan_ConPhongBanCon_TraVe400()
    {
        var parent = await AddDepartmentAsync("P", 1);
        await AddDepartmentAsync("C", 1, parentId: parent.Id);
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        await AssertErrorAsync(await admin.DeleteAsync($"{Base}/{parent.Id}"), HttpStatusCode.BadRequest, "HAS_CHILDREN");
        (await _factory.WithDbAsync(db => db.Departments.AsNoTracking().SingleAsync(d => d.Id == parent.Id))).DeletedAt.Should().BeNull();
    }

    // RBAC-IT-045
    [Fact]
    public async Task XoaPhongBan_PhongBanLa_XoaMem()
    {
        var leaf = await AddDepartmentAsync("L", 1);
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.DeleteAsync($"{Base}/{leaf.Id}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var saved = await _factory.WithDbAsync(db => db.Departments.IgnoreQueryFilters().AsNoTracking().SingleAsync(d => d.Id == leaf.Id));
        saved.DeletedAt.Should().NotBeNull();
        var list = await ReadJsonAsync(await admin.GetAsync(Base));
        list.GetProperty("data").EnumerateArray().Select(d => d.GetProperty("id").GetInt32()).Should().NotContain(leaf.Id);
    }

    // RBAC-IT-046
    [Fact]
    public async Task PhongBan_ChiCoQuyenXem_KhongTaoSuaXoaDuoc()
    {
        var dept = await AddDepartmentAsync("KEEP", 1);
        var viewer = await _factory.CreateClientForUserAsync(ViewerId);
        var body = new { code = "NEW", name = "Phòng mới" };

        (await viewer.PostAsJsonAsync(Base, body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.PutAsJsonAsync($"{Base}/{dept.Id}", body)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.DeleteAsync($"{Base}/{dept.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await _factory.WithDbAsync(async db =>
        {
            (await db.Departments.AnyAsync(d => d.Code == "NEW")).Should().BeFalse();
            var kept = await db.Departments.AsNoTracking().SingleAsync(d => d.Id == dept.Id);
            kept.Code.Should().Be("KEEP");
            kept.DeletedAt.Should().BeNull();
        });
    }

    // RBAC-IT-055 — [BUG-RBAC-10] migration DepartmentManagerUserFk
    [Fact]
    public async Task Migration_ManagerAnhXaVaoManagerUserId_CoKhoaNgoai()
    {
        var dept = await AddDepartmentAsync("MGR", 1, managerId: ManagerUserId);

        await _factory.WithDbAsync(async db =>
        {
            var loaded = await db.Departments.AsNoTracking().Include(d => d.Manager).SingleAsync(d => d.Id == dept.Id);
            loaded.Manager.Should().NotBeNull();
            loaded.Manager!.Id.Should().Be(ManagerUserId);
            loaded.Manager.FullName.Should().Be("Trưởng phòng A");

            var shadowColumns = await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS Value FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'departments' AND column_name = 'manager_id'").SingleAsync();
            shadowColumns.Should().Be(0, "cột ẩn manager_id phải được migration xoá");

            var foreignKeys = await db.Database.SqlQueryRaw<int>(
                "SELECT COUNT(*) AS Value FROM information_schema.key_column_usage WHERE table_schema = DATABASE() AND table_name = 'departments' AND column_name = 'manager_user_id' AND referenced_table_name = 'users'").SingleAsync();
            foreignKeys.Should().Be(1);
        });
    }
}
