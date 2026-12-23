using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Authorization;

/// <summary>
/// RolesController (/api/v1/roles), PermissionsController (/api/v1/permissions/tree) và các ca hạ tầng phân quyền
/// (RBAC-IT-002 … RBAC-IT-036, RBAC-IT-053, RBAC-IT-054). Vai trò là dữ liệu tham chiếu (không bị reset) nên các vai trò
/// test tự tạo được dọn theo tên ở đầu mỗi test.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class RolesControllerIntegrationTests : IAsyncLifetime
{
    private const string InactiveAdminRole = "Admin";

    /// <summary>Vai trò cấp 2 có user-role:view/manage/assign (tương đương “Quản trị chi nhánh” trong plan).</summary>
    private const string RoleManagerRole = "IT Quản trị phân quyền";
    /// <summary>Vai trò cấp 5 chỉ có user:view (không có user-role:view).</summary>
    private const string UserViewerRole = "IT Chỉ xem người dùng";
    /// <summary>Vai trò cấp 5 có user:view phạm vi SITE (RBAC-IT-054).</summary>
    private const string SiteUserViewerRole = "IT Xem người dùng theo site";
    /// <summary>Vai trò rỗng cấp 3 dùng làm đích sửa / xoá / phân quyền.</summary>
    private const string TargetRole = "IT Vai trò đích";
    /// <summary>Vai trò cấp 2 dùng làm đích cho ca “cùng cấp”.</summary>
    private const string SameLevelRole = "IT Vai trò cấp 2";

    private const string CreatedRole = "Thực tập";
    private const string ClonedRole = "Nhà tuyển dụng (bản sao)";

    private static readonly string[] TestRoleNames =
        [TargetRole, SameLevelRole, CreatedRole, ClonedRole];

    private const int AdminId = 7401, CandidateId = 7402, EmployerId = 7403, ManagerId = 7404, ViewerId = 7405,
        MemberA = 7406, MemberB = 7407, SiteViewerId = 7408, Site1User = 7409, Site2User = 7410;

    private readonly HrApiFactory _factory;

    public RolesControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            // Dọn vai trò do test tạo ở lần chạy trước (bảng roles không bị reset)
            var names = TestRoleNames.ToList();
            var stale = await db.Roles.IgnoreQueryFilters().Where(r => names.Contains(r.Name)).ToListAsync();
            if (stale.Count > 0)
            {
                var ids = stale.Select(r => r.Id).ToList();
                db.RolePermissions.RemoveRange(await db.RolePermissions.Where(rp => ids.Contains(rp.RoleId)).ToListAsync());
                db.Roles.RemoveRange(stale);
                await db.SaveChangesAsync();
            }

            await TestDatabaseHelper.EnsureRoleWithPermissionsAsync(db, RoleManagerRole, 2,
                "user-role:view", "user-role:manage", "user-role:assign", "user-role:view_tree");
            await TestDatabaseHelper.EnsureRoleWithPermissionsAsync(db, UserViewerRole, 5, "user:view");

            await TestDatabaseHelper.CreateUserAsync(db, AdminId, "rbac.admin@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateUserAsync(db, CandidateId, "rbac.candidate@example.com", TestRoles.Candidate);
            await TestDatabaseHelper.CreateUserAsync(db, EmployerId, "rbac.employer@example.com", TestRoles.Employer);
            await TestDatabaseHelper.CreateUserAsync(db, ManagerId, "rbac.manager@example.com", RoleManagerRole);
            await TestDatabaseHelper.CreateUserAsync(db, ViewerId, "rbac.viewer@example.com", UserViewerRole);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ───────────── helpers ─────────────

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status);
        var json = await ReadJsonAsync(response);
        json.GetProperty("success").GetBoolean().Should().BeFalse();
        json.GetProperty("error").GetProperty("code").GetString().Should().Be(code);
    }

    private Task<int> RoleIdAsync(string name) =>
        _factory.WithDbAsync(db => db.Roles.IgnoreQueryFilters().Where(r => r.Name == name).Select(r => r.Id).FirstAsync());

    /// <summary>Tạo vai trò rỗng trực tiếp trong DB (RoleLevelId hợp lệ).</summary>
    private Task<int> CreateRoleInDbAsync(string name, int level) => _factory.WithDbAsync(async db =>
    {
        var roleLevel = await db.RoleLevels.OrderBy(l => l.Level == level ? 0 : 1).ThenBy(l => l.Level).FirstAsync();
        var role = new Role { Name = name, Level = level, RoleLevelId = roleLevel.Id, IsActive = true };
        db.Roles.Add(role);
        await db.SaveChangesAsync();
        return role.Id;
    });

    private static StringContent JsonString(string value) =>
        new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    // ───────────── GET /roles ─────────────

    // RBAC-IT-002
    [Fact]
    public async Task LayVaiTro_LocVaPhanTrang_TraVeDung()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var expectedTotal = await _factory.WithDbAsync(db => db.Roles
            .CountAsync(r => r.IsActive && (r.Name.Contains("tuyển") || (r.Description != null && r.Description.Contains("tuyển")))));
        expectedTotal.Should().BeGreaterThan(0, "vai trò “Nhà tuyển dụng” được seed sẵn");

        var response = await admin.GetAsync("/api/v1/roles?search=tuy%E1%BB%83n&isActive=true&page=1&pageSize=5");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        var items = data.GetProperty("items").EnumerateArray().ToList();
        items.Should().NotBeEmpty().And.HaveCountLessThanOrEqualTo(5);
        items.Should().OnlyContain(i => i.GetProperty("isActive").GetBoolean());
        items.Select(i => i.GetProperty("name").GetString()).Should().Contain(TestRoles.Employer);
        var meta = data.GetProperty("meta");
        meta.GetProperty("total").GetInt64().Should().Be(expectedTotal);
        meta.GetProperty("page").GetInt32().Should().Be(1);
        meta.GetProperty("pageSize").GetInt32().Should().Be(5);
    }

    // RBAC-IT-003 [BUG-RBAC-04]
    [Fact]
    public async Task LayVaiTro_PhanTrangKhongHopLe_DuocChuanHoa()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.GetAsync("/api/v1/roles?page=0&pageSize=0");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var meta = (await ReadJsonAsync(response)).GetProperty("data").GetProperty("meta");
        meta.GetProperty("page").GetInt32().Should().Be(1);
        meta.GetProperty("pageSize").GetInt32().Should().Be(20);

        var huge = await admin.GetAsync("/api/v1/roles?page=-1&pageSize=5000");
        huge.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadJsonAsync(huge)).GetProperty("data").GetProperty("meta").GetProperty("pageSize").GetInt32().Should().Be(200);
    }

    // RBAC-IT-004
    [Fact]
    public async Task LayVaiTro_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/roles");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── GET /roles/levels ─────────────

    // RBAC-IT-005
    [Fact]
    public async Task LayCapVaiTro_TraVeDanhSachSapXep()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.GetAsync("/api/v1/roles/levels");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var levels = (await ReadJsonAsync(response)).GetProperty("data").EnumerateArray()
            .Select(l => l.GetProperty("level").GetInt32()).ToList();
        levels.Should().NotBeEmpty().And.BeInAscendingOrder();
        levels.Should().Contain(0);
    }

    // RBAC-IT-006
    [Fact]
    public async Task LayCapVaiTro_KhongDuQuyen_TraVe403Va401()
    {
        var candidate = await _factory.CreateClientForUserAsync(CandidateId);

        (await candidate.GetAsync("/api/v1/roles/levels")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.CreateAnonymousClient().GetAsync("/api/v1/roles/levels")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── GET /roles/{id} ─────────────

    // RBAC-IT-007
    [Fact]
    public async Task XemVaiTro_SuperAdmin_LaVaiTroHeThong()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var superAdminRoleId = await RoleIdAsync(TestRoles.SuperAdmin);

        var response = await admin.GetAsync($"/api/v1/roles/{superAdminRoleId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await ReadJsonAsync(response)).GetProperty("data");
        data.GetProperty("isSystem").GetBoolean().Should().BeTrue();
        data.GetProperty("name").GetString().Should().Be(TestRoles.SuperAdmin);
        data.GetProperty("permissions").GetArrayLength().Should().BeGreaterThan(0);
    }

    // RBAC-IT-008
    [Fact]
    public async Task XemVaiTro_KhongTonTai_TraVe404()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        await AssertErrorAsync(await admin.GetAsync("/api/v1/roles/99999"), HttpStatusCode.NotFound, "ROLE_NOT_FOUND");
    }

    // RBAC-IT-009
    [Fact]
    public async Task XemVaiTro_NhaTuyenDung_TraVe403()
    {
        var employer = await _factory.CreateClientForUserAsync(EmployerId);
        var candidateRoleId = await RoleIdAsync(TestRoles.Candidate);

        (await employer.GetAsync($"/api/v1/roles/{candidateRoleId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // ───────────── POST /roles ─────────────

    // RBAC-IT-010
    [Fact]
    public async Task TaoVaiTro_HopLe_TraVe201()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.PostAsJsonAsync("/api/v1/roles", new { name = CreatedRole, level = 4 });

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        response.Headers.Location.Should().NotBeNull();
        var id = (await ReadJsonAsync(response)).GetProperty("data").GetInt32();
        await _factory.WithDbAsync(async db =>
        {
            var role = await db.Roles.AsNoTracking().SingleAsync(r => r.Id == id);
            role.Name.Should().Be(CreatedRole);
            role.IsActive.Should().BeTrue();
            (await db.RoleChangeLogs.AnyAsync(l => l.RoleId == id && l.Action == RoleChangeAction.ROLE_CREATED)).Should().BeTrue();
        });
    }

    // RBAC-IT-011
    [Fact]
    public async Task TaoVaiTro_TrungTen_TraVe409()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.PostAsJsonAsync("/api/v1/roles", new { name = TestRoles.Candidate, level = 5 });

        await AssertErrorAsync(response, HttpStatusCode.Conflict, "ROLE_NAME_DUPLICATE");
    }

    // RBAC-IT-012
    [Fact]
    public async Task TaoVaiTro_CapCaoHonMinh_TraVe403()
    {
        var manager = await _factory.CreateClientForUserAsync(ManagerId);

        var response = await manager.PostAsJsonAsync("/api/v1/roles", new { name = CreatedRole, level = 0 });

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await _factory.WithDbAsync(db => db.Roles.IgnoreQueryFilters().AnyAsync(r => r.Name == CreatedRole))).Should().BeFalse();
    }

    // RBAC-IT-013
    [Fact]
    public async Task TaoVaiTro_TenQuaNgan_TraVe400()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.PostAsJsonAsync("/api/v1/roles", new { name = "A", level = 4 });

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    // ───────────── PUT /roles/{id} ─────────────

    // RBAC-IT-015
    [Fact]
    public async Task SuaVaiTro_SuperAdmin_TraVe403()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var id = await RoleIdAsync(TestRoles.SuperAdmin);

        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{id}",
            new { id, name = "Siêu quản trị", level = 0, description = (string?)null, isActive = true });

        await AssertErrorAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await RoleIdAsync(TestRoles.SuperAdmin)).Should().Be(id, "tên vai trò hệ thống không đổi");
    }

    // RBAC-IT-016
    [Fact]
    public async Task SuaVaiTro_IdKhongKhop_TraVe400()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var id = await CreateRoleInDbAsync(TargetRole, 3);

        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{id}",
            new { id = id + 1, name = TargetRole, level = 3, isActive = true });

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "INVALID_ID");
    }

    // RBAC-IT-017
    [Fact]
    public async Task SuaVaiTro_KhongTonTai_TraVe404()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.PutAsJsonAsync("/api/v1/roles/99999",
            new { id = 99999, name = "Không tồn tại", level = 3, isActive = true });

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "ROLE_NOT_FOUND");
    }

    // ───────────── DELETE /roles/{id} ─────────────

    // RBAC-IT-018
    [Fact]
    public async Task XoaVaiTro_KhongThanhVien_XoaMem()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var id = await CreateRoleInDbAsync(TargetRole, 3);

        var response = await admin.DeleteAsync($"/api/v1/roles/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.WithDbAsync(async db =>
        {
            (await db.Roles.IgnoreQueryFilters().AsNoTracking().SingleAsync(r => r.Id == id)).IsActive.Should().BeFalse();
            (await db.RoleChangeLogs.AnyAsync(l => l.RoleId == id && l.Action == RoleChangeAction.ROLE_DELETED)).Should().BeTrue();
        });
    }

    // RBAC-IT-019
    [Fact]
    public async Task XoaVaiTro_CoNguoiDung_TraVe409()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var id = await RoleIdAsync(TestRoles.Candidate);

        await AssertErrorAsync(await admin.DeleteAsync($"/api/v1/roles/{id}"), HttpStatusCode.Conflict, "ROLE_HAS_USERS");
        (await _factory.WithDbAsync(db => db.Roles.AsNoTracking().SingleAsync(r => r.Id == id))).IsActive.Should().BeTrue();
    }

    // RBAC-IT-020
    [Fact]
    public async Task XoaVaiTro_CungCap_TraVe403()
    {
        var manager = await _factory.CreateClientForUserAsync(ManagerId);
        var id = await CreateRoleInDbAsync(SameLevelRole, 2);

        var response = await manager.DeleteAsync($"/api/v1/roles/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.Roles.AsNoTracking().SingleAsync(r => r.Id == id))).IsActive.Should().BeTrue();
    }

    // ───────────── PUT /roles/{id}/permissions ─────────────

    // RBAC-IT-022
    [Fact]
    public async Task PhanQuyenVaiTro_QuyenKhongTonTai_TraVe404()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var id = await CreateRoleInDbAsync(TargetRole, 3);
        var jobView = await _factory.WithDbAsync(async db =>
        {
            var permissionId = await db.Permissions.Where(p => p.Code == "user:view").Select(p => p.Id).FirstAsync();
            db.RolePermissions.Add(new RolePermission { RoleId = id, PermissionId = permissionId, DataScope = DataScope.OWN });
            await db.SaveChangesAsync();
            return permissionId;
        });

        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{id}/permissions",
            new { roleId = id, permissions = new[] { new { permissionId = 99999, dataScope = "ALL" } } });

        await AssertErrorAsync(response, HttpStatusCode.NotFound, "PERMISSION_NOT_FOUND");
        var matrix = await _factory.WithDbAsync(db => db.RolePermissions.Where(rp => rp.RoleId == id).Select(rp => rp.PermissionId).ToListAsync());
        matrix.Should().Equal(jobView);
    }

    // RBAC-IT-023
    [Fact]
    public async Task PhanQuyenVaiTro_IdKhongKhop_TraVe400()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var id = await CreateRoleInDbAsync(TargetRole, 3);

        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{id}/permissions",
            new { roleId = id + 1, permissions = System.Array.Empty<object>() });

        await AssertErrorAsync(response, HttpStatusCode.BadRequest, "INVALID_ID");
    }

    // RBAC-IT-024
    [Fact]
    public async Task PhanQuyenVaiTro_SuperAdmin_TraVe403()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var id = await RoleIdAsync(TestRoles.SuperAdmin);
        var before = await _factory.WithDbAsync(db => db.RolePermissions.CountAsync(rp => rp.RoleId == id));

        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{id}/permissions",
            new { roleId = id, permissions = System.Array.Empty<object>() });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.RolePermissions.CountAsync(rp => rp.RoleId == id))).Should().Be(before);
    }

    // ───────────── POST /roles/{id}/clone ─────────────

    // RBAC-IT-025
    [Fact]
    public async Task NhanBanVaiTro_HopLe_SaoChepQuyen()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var sourceId = await RoleIdAsync(TestRoles.Employer);

        var response = await admin.PostAsync($"/api/v1/roles/{sourceId}/clone", JsonString(ClonedRole));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var newId = (await ReadJsonAsync(response)).GetProperty("data").GetInt32();
        newId.Should().NotBe(sourceId);
        await _factory.WithDbAsync(async db =>
        {
            var source = await db.RolePermissions.Where(rp => rp.RoleId == sourceId)
                .Select(rp => new { rp.PermissionId, rp.DataScope }).ToListAsync();
            var clone = await db.RolePermissions.Where(rp => rp.RoleId == newId)
                .Select(rp => new { rp.PermissionId, rp.DataScope }).ToListAsync();
            clone.Should().BeEquivalentTo(source);
            (await db.Roles.AsNoTracking().SingleAsync(r => r.Id == newId)).Name.Should().Be(ClonedRole);
            (await db.RoleChangeLogs.AnyAsync(l => l.RoleId == newId && l.Action == RoleChangeAction.ROLE_CLONED)).Should().BeTrue();
        });
    }

    // RBAC-IT-026 [BUG-RBAC-03]
    [Fact]
    public async Task NhanBanVaiTro_TenTrung_TraVe409()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var sourceId = await RoleIdAsync(TestRoles.Employer);
        var before = await _factory.WithDbAsync(db => db.Roles.IgnoreQueryFilters().CountAsync());

        var response = await admin.PostAsync($"/api/v1/roles/{sourceId}/clone", JsonString(TestRoles.Candidate));

        await AssertErrorAsync(response, HttpStatusCode.Conflict, "ROLE_NAME_DUPLICATE");
        (await _factory.WithDbAsync(db => db.Roles.IgnoreQueryFilters().CountAsync())).Should().Be(before);
    }

    // RBAC-IT-027
    [Fact]
    public async Task NhanBanVaiTro_DuLieuKhongHopLe_TraVeLoi()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var sourceId = await RoleIdAsync(TestRoles.Employer);

        await AssertErrorAsync(await admin.PostAsync("/api/v1/roles/99999/clone", JsonString("Bản sao lạ")),
            HttpStatusCode.NotFound, "SOURCE_ROLE_NOT_FOUND");
        await AssertErrorAsync(await admin.PostAsync($"/api/v1/roles/{sourceId}/clone", JsonString("")),
            HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    // ───────────── GET /roles/{id}/logs ─────────────

    // RBAC-IT-028
    [Fact]
    public async Task LayLogVaiTro_TraVeMoiNhatTruoc()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var id = await CreateRoleInDbAsync(TargetRole, 3);
        await _factory.WithDbAsync(async db =>
        {
            db.RoleChangeLogs.Add(new RoleChangeLog
            {
                RoleId = id, UserId = AdminId, Username = "old", Action = RoleChangeAction.ROLE_CREATED,
                CreatedAt = System.DateTime.Now.AddDays(-1), UpdatedAt = System.DateTime.Now.AddDays(-1),
            });
            await db.SaveChangesAsync();
        });
        (await admin.PutAsJsonAsync($"/api/v1/roles/{id}/users", new[] { CandidateId })).StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await admin.GetAsync($"/api/v1/roles/{id}/logs");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var logs = (await ReadJsonAsync(response)).GetProperty("data").EnumerateArray().ToList();
        logs.Should().HaveCountGreaterThanOrEqualTo(2);
        logs[0].GetProperty("action").GetString().Should().Be("USER_ASSIGNED");
        logs.Select(l => l.GetProperty("createdAt").GetDateTime()).Should().BeInDescendingOrder();
    }

    // RBAC-IT-029
    [Fact]
    public async Task LayLogVaiTro_ChiCoUserView_TraVe403()
    {
        var viewer = await _factory.CreateClientForUserAsync(ViewerId);
        var id = await RoleIdAsync(TestRoles.Candidate);

        (await viewer.GetAsync($"/api/v1/roles/{id}/logs")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await viewer.GetAsync("/api/v1/roles")).StatusCode.Should().Be(HttpStatusCode.OK, "user:view vẫn được xem danh sách vai trò");
    }

    // RBAC-IT-030
    [Fact]
    public async Task LayLogVaiTro_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/roles/1/logs");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── PUT /roles/{id}/users ─────────────

    // RBAC-IT-032
    [Fact]
    public async Task GanNguoiDungVaoVaiTro_HopLe_TraVe200()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, MemberA, "rbac.member.a@example.com", TestRoles.Candidate);
            await TestDatabaseHelper.CreateUserAsync(db, MemberB, "rbac.member.b@example.com", TestRoles.Candidate);
        });
        var admin = await _factory.CreateClientForUserAsync(AdminId);
        var id = await CreateRoleInDbAsync(TargetRole, 3);

        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{id}/users", new[] { MemberA, MemberB });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.WithDbAsync(async db =>
        {
            var members = await db.UserRoles.Where(ur => ur.RoleId == id).Select(ur => ur.UserId).ToListAsync();
            members.Should().BeEquivalentTo(new[] { MemberA, MemberB });
            (await db.RoleChangeLogs.CountAsync(l => l.RoleId == id && l.Action == RoleChangeAction.USER_ASSIGNED)).Should().Be(2);
        });
    }

    // RBAC-IT-033
    [Fact]
    public async Task GanNguoiDungVaoVaiTro_CapCaoHon_TraVe403()
    {
        var manager = await _factory.CreateClientForUserAsync(ManagerId);
        var superAdminRoleId = await RoleIdAsync(TestRoles.SuperAdmin);

        var response = await manager.PutAsJsonAsync($"/api/v1/roles/{superAdminRoleId}/users", new[] { AdminId, ManagerId });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.UserRoles.AnyAsync(ur => ur.UserId == ManagerId && ur.RoleId == superAdminRoleId)))
            .Should().BeFalse();
    }

    // ───────────── GET /permissions/tree ─────────────

    // RBAC-IT-035
    [Fact]
    public async Task LayCayQuyen_TraVeCauTrucMenuModuleAction()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.GetAsync("/api/v1/permissions/tree");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var roots = (await ReadJsonAsync(response)).GetProperty("data").EnumerateArray().ToList();
        roots.Should().NotBeEmpty();
        roots.Should().OnlyContain(r => r.GetProperty("level").GetString() == "MENU");

        var actions = new List<JsonElement>();
        void Collect(JsonElement node)
        {
            if (node.GetProperty("level").GetString() == "ACTION") actions.Add(node);
            foreach (var child in node.GetProperty("children").EnumerateArray()) Collect(child);
        }
        roots.ForEach(Collect);
        actions.Should().NotBeEmpty();
        actions.Should().OnlyContain(a => !string.IsNullOrEmpty(a.GetProperty("code").GetString())
                                          && a.GetProperty("children").GetArrayLength() == 0);
        actions.Select(a => a.GetProperty("code").GetString()).Should().Contain("user-role:view");
    }

    // RBAC-IT-036
    [Fact]
    public async Task LayCayQuyen_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/permissions/tree");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ───────────── Hạ tầng phân quyền ─────────────

    // RBAC-IT-053
    [Fact]
    public async Task IsAdmin_VaiTroAdminDaTat_TraVe403()
    {
        await _factory.WithDbAsync(async db =>
        {
            // Vai trò tên "Admin" (nhánh IsAdmin đọc DB) nhưng đã bị tắt
            var role = await db.Roles.FirstOrDefaultAsync(r => r.Name == InactiveAdminRole);
            if (role == null)
            {
                var level = await db.RoleLevels.FirstAsync(l => l.Level == 1);
                role = new Role { Name = InactiveAdminRole, Level = 1, RoleLevelId = level.Id };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
            }
            role.IsActive = false;
            await db.SaveChangesAsync();
            (await db.Roles.AsNoTracking().SingleAsync(r => r.Id == role.Id)).IsActive.Should().BeFalse();

            await TestDatabaseHelper.CreateUserAsync(db, 720, "former.admin@example.com", TestRoles.Candidate);
            db.UserRoles.Add(new UserRole { UserId = 720, RoleId = role.Id });
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(720);

        var response = await client.GetAsync("/api/v1/log-activities?moduleName=Job&entityId=1");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // RBAC-IT-041 [BUG-RBAC-01]
    [Fact]
    public async Task CreateDepartment_IsActiveFalse_GiuGiaTriGuiLen()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.PostAsJsonAsync("/api/v1/departments", new { code = "KT", name = "Kế toán", isActive = false });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        await _factory.WithDbAsync(async db =>
            (await db.Departments.AsNoTracking().SingleAsync(d => d.Code == "KT")).IsActive.Should().BeFalse());
    }

    // RBAC-IT-054
    [Fact]
    public async Task XSiteId_SiteKhongDuocPhep_BiBoQua()
    {
        await _factory.WithDbAsync(async db =>
        {
            db.Sites.Add(new Site { Id = 2, Code = "S2", Name = "Chi nhánh 2", CompanyId = TestDatabaseHelper.DefaultCompanyId });
            await db.SaveChangesAsync();

            // Vai trò có user:view phạm vi SITE
            var role = await db.Roles.FirstOrDefaultAsync(r => r.Name == SiteUserViewerRole);
            if (role == null)
            {
                var level = await db.RoleLevels.FirstAsync(l => l.Level == 5);
                role = new Role { Name = SiteUserViewerRole, Level = 5, RoleLevelId = level.Id, IsActive = true };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                var permissionId = await db.Permissions.Where(p => p.Code == "user:view").Select(p => p.Id).FirstAsync();
                db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permissionId, DataScope = DataScope.SITE });
                await db.SaveChangesAsync();
            }

            await TestDatabaseHelper.CreateUserAsync(db, SiteViewerId, "rbac.siteviewer@example.com", SiteUserViewerRole);
            await TestDatabaseHelper.CreateUserAsync(db, Site1User, "rbac.site1@example.com", TestRoles.Candidate);
            var other = await TestDatabaseHelper.CreateUserAsync(db, Site2User, "rbac.site2@example.com", TestRoles.Candidate);
            other.SiteId = 2;
            await db.SaveChangesAsync();
        });
        var identity = await _factory.GetIdentityAsync(SiteViewerId);
        var client = _factory.CreateClientAs(identity with { SiteId = TestDatabaseHelper.DefaultSiteId });
        client.DefaultRequestHeaders.Add("X-Site-Id", "2");

        var response = await client.GetAsync("/api/v1/users?pageSize=100");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var ids = (await ReadJsonAsync(response)).GetProperty("data").GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("id").GetInt32()).ToList();
        ids.Should().NotContain(Site2User, "header X-Site-Id trỏ tới site không được phép phải bị bỏ qua");
        ids.Should().Contain(Site1User, "người phạm vi SITE vẫn xem được dữ liệu site của mình");
    }
}
