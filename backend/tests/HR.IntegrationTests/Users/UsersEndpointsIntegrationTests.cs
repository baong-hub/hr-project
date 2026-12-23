using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Authentication;
using HR.IntegrationTests.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace HR.IntegrationTests.Users;

/// <summary>14 endpoint của UsersController: HTTP → DB (USER-IT-002 … USER-IT-050).</summary>
[Collection(IntegrationTestCollection.Name)]
public class UsersEndpointsIntegrationTests : IAsyncLifetime
{
    private const int SuperAdminId = 810;
    private const int BranchAdminId = 811;
    private const int CandidateId = 812;
    private const int EmployerUserId = 813;
    private const int OtherUserId = 814;

    private const string RoleAssignerRole = "IT Quản trị phân quyền";

    private readonly HrApiFactory _factory;

    public UsersEndpointsIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.EnsureBranchAdminRoleAsync(db);
            await TestDatabaseHelper.CreateUserAsync(db, SuperAdminId, "admin810@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateUserAsync(db, BranchAdminId, "branch811@example.com", TestRoles.BranchAdmin);
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateId);
            await TestDatabaseHelper.CreateUserAsync(db, EmployerUserId, "employer813@example.com", TestRoles.Employer);
            await TestDatabaseHelper.CreateUserAsync(db, OtherUserId, "other814@example.com", TestRoles.Candidate);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ───────────── helpers ─────────────

    private Task<HttpClient> SuperAdmin() => _factory.CreateClientForUserAsync(SuperAdminId);

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        return JsonDocument.Parse(json).RootElement.GetProperty("data");
    }

    private static async Task ShouldFailAsync(HttpResponseMessage response, HttpStatusCode status, string? code = null)
    {
        response.StatusCode.Should().Be(status, await response.Content.ReadAsStringAsync());
        if (code != null) (await AuthTestSupport.ErrorCodeAsync(response)).Should().Be(code);
    }

    private async Task<int> RoleIdAsync(string name) =>
        await _factory.WithDbAsync(db => db.Roles.Where(r => r.Name == name).Select(r => r.Id).FirstAsync());

    private static object UpdateBody(int id, string email, bool isActive = true, AccountType type = AccountType.User, List<int>? roleIds = null) => new
    {
        id,
        fullName = "Tên đã sửa",
        email,
        phone = "0911000111",
        address = "Hà Nội",
        accountType = type.ToString(),
        siteId = TestDatabaseHelper.DefaultSiteId,
        accessibleSiteIds = new[] { TestDatabaseHelper.DefaultSiteId },
        isActive,
        roleIds = roleIds ?? [],
    };

    private async Task<object> UpdateBodyForAsync(int id, bool isActive = true, string? email = null)
    {
        var (currentEmail, roleIds) = await _factory.WithDbAsync(async db =>
        {
            var e = await db.Users.Where(u => u.Id == id).Select(u => u.Email).FirstAsync();
            var r = await db.UserRoles.Where(ur => ur.UserId == id).Select(ur => ur.RoleId).ToListAsync();
            return (e, r);
        });
        return UpdateBody(id, email ?? currentEmail, isActive, roleIds: roleIds);
    }

    private async Task<object> CreateBodyAsync(string username, string email, string password = "Secret@123",
        string accountType = "User", List<int>? roleIds = null) => new
    {
        username,
        password,
        fullName = "Nguyễn Văn Mới",
        email,
        phone = "0911222333",
        address = "Hà Nội",
        accountType,
        siteId = TestDatabaseHelper.DefaultSiteId,
        accessibleSiteIds = new[] { TestDatabaseHelper.DefaultSiteId },
        roleIds = roleIds ?? [await RoleIdAsync(TestRoles.Candidate)],
    };

    /// <summary>Đăng nhập thật (JWT) cho tài khoản <paramref name="id"/>; trả client Bearer + refresh token.</summary>
    private async Task<(HttpClient Client, string RefreshToken, string Email)> LoginRealAsync(int id, string roleName)
    {
        var email = $"jwt{id}@example.com";
        await AuthTestSupport.CreateUserWithPasswordAsync(_factory, id, email, roleName);
        var login = await AuthTestSupport.LoginAsync(AuthTestSupport.AnonymousClient(_factory), email);
        var bearer = AuthTestSupport.BearerClient(_factory, login.AccessToken);
        (await bearer.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        return (bearer, login.RefreshToken, email);
    }

    // ───────────── GET /users ─────────────

    // USER-IT-002
    [Fact]
    public async Task LayDanhSach_TimKiemVaPhanTrang_TraVeDung()
    {
        await _factory.WithDbAsync(async db =>
        {
            for (var i = 0; i < 3; i++)
                await TestDatabaseHelper.CreateUserAsync(db, 820 + i, $"nguyen{i}@example.com", TestRoles.Candidate);
        });
        var client = await SuperAdmin();

        var response = await client.GetAsync("/api/v1/users?keyword=nguyen&page=1&pageSize=2");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = await DataAsync(response);
        data.GetProperty("items").GetArrayLength().Should().Be(2);
        data.GetProperty("items").EnumerateArray().Should().OnlyContain(u => u.GetProperty("username").GetString()!.Contains("nguyen"));
        data.GetProperty("meta").GetProperty("total").GetInt32().Should().Be(3);
    }

    // USER-IT-003
    [Fact]
    public async Task LayDanhSach_PhanTrangBatThuong_DuocChuanHoa()
    {
        var client = await SuperAdmin();

        var response = await client.GetAsync("/api/v1/users?page=0&pageSize=5000");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var meta = (await DataAsync(response)).GetProperty("meta");
        meta.GetProperty("page").GetInt32().Should().Be(1);
        meta.GetProperty("pageSize").GetInt32().Should().Be(200);
    }

    // ───────────── GET /users/{id} ─────────────

    // USER-IT-004
    [Fact]
    public async Task XemChiTiet_TonTai_TraVe200KhongLoMatKhau()
    {
        await _factory.WithDbAsync(async db =>
        {
            db.UserSites.Add(new UserSite { UserId = CandidateId, SiteId = TestDatabaseHelper.DefaultSiteId });
            await db.SaveChangesAsync();
        });
        var client = await SuperAdmin();

        var response = await client.GetAsync($"/api/v1/users/{CandidateId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var json = await response.Content.ReadAsStringAsync();
        json.Should().NotContainEquivalentOf("passwordHash").And.NotContain("not-a-real-hash");
        var data = await DataAsync(response);
        data.GetProperty("roleIds").EnumerateArray().Select(e => e.GetInt32()).Should().Equal(await RoleIdAsync(TestRoles.Candidate));
        data.GetProperty("accessibleSiteIds").EnumerateArray().Select(e => e.GetInt32()).Should().Equal(TestDatabaseHelper.DefaultSiteId);
    }

    // USER-IT-005
    [Fact]
    public async Task XemChiTiet_KhongTonTai_TraVe404()
    {
        var client = await SuperAdmin();

        await ShouldFailAsync(await client.GetAsync("/api/v1/users/99999"), HttpStatusCode.NotFound, "USER_NOT_FOUND");
    }

    // USER-IT-006
    [Fact]
    public async Task XemChiTiet_UngVien_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        await ShouldFailAsync(await client.GetAsync($"/api/v1/users/{OtherUserId}"), HttpStatusCode.Forbidden);
    }

    // ───────────── POST /users ─────────────

    // USER-IT-007
    [Fact]
    public async Task TaoTaiKhoan_HopLe_TraVe201()
    {
        var client = await SuperAdmin();

        var response = await client.PostAsJsonAsync("/api/v1/users", await CreateBodyAsync("nv.it007", "nv.it007@example.com"));

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var id = (await DataAsync(response)).GetInt32();
        response.Headers.Location!.ToString().Should().EndWithEquivalentOf($"/api/v1/users/{id}");
        await _factory.WithDbAsync(async db =>
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id);
            user.PasswordHash.Should().StartWith("$2", "chỉ lưu BCrypt hash");
            (await db.UserRoles.AnyAsync(ur => ur.UserId == id)).Should().BeTrue();
            (await db.UserPermissions.AnyAsync(up => up.UserId == id)).Should().BeTrue();
        });
    }

    // USER-IT-008
    [Fact]
    public async Task TaoTaiKhoan_TrungTenHoacEmail_TraVe409()
    {
        var client = await SuperAdmin();
        (await client.PostAsJsonAsync("/api/v1/users", await CreateBodyAsync("nv.it008", "nv.it008@example.com")))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        await ShouldFailAsync(await client.PostAsJsonAsync("/api/v1/users", await CreateBodyAsync("nv.it008", "khac@example.com")),
            HttpStatusCode.Conflict, "USER_EXISTS");
        await ShouldFailAsync(await client.PostAsJsonAsync("/api/v1/users", await CreateBodyAsync("nv.it008b", "nv.it008@example.com")),
            HttpStatusCode.Conflict, "EMAIL_EXISTS");
    }

    // USER-IT-009
    [Fact]
    public async Task TaoTaiKhoan_DuLieuKhongHopLe_TraVe400()
    {
        var client = await SuperAdmin();

        var response = await client.PostAsJsonAsync("/api/v1/users", await CreateBodyAsync("nv.it009", "nv.it009@example.com", password: "abc", roleIds: []));

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        (await AuthTestSupport.ErrorFieldsAsync(response)).Should().Contain("Password").And.Contain("RoleIds");
    }

    // USER-IT-010
    [Fact]
    public async Task TaoTaiKhoan_CapThapTaoAdmin_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(BranchAdminId);

        await ShouldFailAsync(await client.PostAsJsonAsync("/api/v1/users", await CreateBodyAsync("nv.it010a", "nv.it010a@example.com", accountType: "Admin")),
            HttpStatusCode.Forbidden, "FORBIDDEN");
        await ShouldFailAsync(await client.PostAsJsonAsync("/api/v1/users",
                await CreateBodyAsync("nv.it010b", "nv.it010b@example.com", roleIds: [await RoleIdAsync(TestRoles.SuperAdmin)])),
            HttpStatusCode.Forbidden, "FORBIDDEN");
        (await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Username.StartsWith("nv.it010")))).Should().BeFalse();
    }

    // USER-IT-011
    [Fact]
    public async Task TaoTaiKhoan_UngVien_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        await ShouldFailAsync(await client.PostAsJsonAsync("/api/v1/users", await CreateBodyAsync("nv.it011", "nv.it011@example.com")),
            HttpStatusCode.Forbidden);
    }

    // ───────────── PUT /users/{id} ─────────────

    // USER-IT-012
    [Fact]
    public async Task SuaTaiKhoan_KhoaTaiKhoan_DaPhienNgay()
    {
        const int id = 830;
        var (bearer, refreshToken, _) = await LoginRealAsync(id, TestRoles.Candidate);
        var admin = await SuperAdmin();

        var response = await admin.PutAsJsonAsync($"/api/v1/users/{id}", await UpdateBodyForAsync(id, isActive: false));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await bearer.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await AuthTestSupport.AnonymousClient(_factory).PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // USER-IT-013
    [Fact]
    public async Task SuaTaiKhoan_IdKhongKhop_TraVe400()
    {
        var client = await SuperAdmin();

        var response = await client.PutAsJsonAsync($"/api/v1/users/{CandidateId}", UpdateBody(OtherUserId, "other814@example.com", roleIds: [1]));

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "INVALID_ID");
    }

    // USER-IT-014
    [Fact]
    public async Task SuaTaiKhoan_KhongTonTai_TraVe404()
    {
        var client = await SuperAdmin();

        var response = await client.PutAsJsonAsync("/api/v1/users/99999",
            UpdateBody(99999, "khongco@example.com", roleIds: [await RoleIdAsync(TestRoles.Candidate)]));

        await ShouldFailAsync(response, HttpStatusCode.NotFound, "USER_NOT_FOUND");
    }

    // USER-IT-015
    [Fact]
    public async Task SuaTaiKhoan_CapThapSuaSuperAdmin_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(BranchAdminId);

        var response = await client.PutAsJsonAsync($"/api/v1/users/{SuperAdminId}", await UpdateBodyForAsync(SuperAdminId));

        await ShouldFailAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == SuperAdminId)))
            .FullName.Should().NotBe("Tên đã sửa");
    }

    // USER-IT-016
    [Fact]
    public async Task SuaTaiKhoan_EmailTrung_TraVe409()
    {
        var client = await SuperAdmin();

        var response = await client.PutAsJsonAsync($"/api/v1/users/{OtherUserId}", await UpdateBodyForAsync(OtherUserId, email: "employer813@example.com"));

        await ShouldFailAsync(response, HttpStatusCode.Conflict, "EMAIL_EXISTS");
    }

    // ───────────── DELETE /users/{id} ─────────────

    // USER-IT-017
    [Fact]
    public async Task XoaTaiKhoan_HopLe_KhoaVaDaPhien()
    {
        const int id = 831;
        var (bearer, _, _) = await LoginRealAsync(id, TestRoles.Candidate);
        var admin = await SuperAdmin();

        var response = await admin.DeleteAsync($"/api/v1/users/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var user = await _factory.WithDbAsync(db => db.Users.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(u => u.Id == id));
        user.Should().NotBeNull("xoá mềm: bản ghi vẫn còn");
        user!.IsActive.Should().BeFalse();
        (await bearer.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // USER-IT-018
    [Fact]
    public async Task XoaTaiKhoan_KhongTonTai_TraVe404()
    {
        var client = await SuperAdmin();

        await ShouldFailAsync(await client.DeleteAsync("/api/v1/users/99999"), HttpStatusCode.NotFound, "USER_NOT_FOUND");
    }

    // USER-IT-019
    [Fact]
    public async Task XoaTaiKhoan_NhaTuyenDung_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);

        await ShouldFailAsync(await client.DeleteAsync($"/api/v1/users/{OtherUserId}"), HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == OtherUserId))).IsActive.Should().BeTrue();
    }

    // ───────────── PUT /users/{id}/reset-password ─────────────

    // USER-IT-021
    [Fact]
    public async Task DatLaiMatKhau_HopLe_DaPhienCu()
    {
        const int id = 832;
        var (bearer, _, email) = await LoginRealAsync(id, TestRoles.Candidate);
        var admin = await SuperAdmin();

        var response = await admin.PutAsJsonAsync($"/api/v1/users/{id}/reset-password", new { id, newPassword = "NewPass123" });

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await bearer.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await AuthTestSupport.LoginAsync(AuthTestSupport.AnonymousClient(_factory), email, "NewPass123");
    }

    // USER-IT-022
    [Fact]
    public async Task DatLaiMatKhau_MatKhauYeu_TraVe400()
    {
        var client = await SuperAdmin();

        var response = await client.PutAsJsonAsync($"/api/v1/users/{CandidateId}/reset-password", new { id = CandidateId, newPassword = "abc" });

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    // USER-IT-023
    [Fact]
    public async Task DatLaiMatKhau_IdKhongKhop_TraVe400()
    {
        var client = await SuperAdmin();

        var response = await client.PutAsJsonAsync($"/api/v1/users/{CandidateId}/reset-password", new { id = OtherUserId, newPassword = "NewPass123" });

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "INVALID_ID");
    }

    // ───────────── POST /users/{id}/avatar ─────────────

    private static byte[] JpegImage(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        var random = new Random(42);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                bitmap.SetPixel(x, y, new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));
        using var data = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Jpeg, 100);
        return data.ToArray();
    }

    private static MultipartFormDataContent FileForm(byte[] bytes, string fileName, string contentType)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", fileName } };
    }

    private string PhysicalPath(string url)
    {
        var env = _factory.Services.GetRequiredService<IWebHostEnvironment>();
        var webRoot = env.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        return Path.Combine(webRoot, url.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
    }

    // USER-IT-025
    [Fact]
    public async Task TaiAnh_HopLe_TraVeDuongDanPng()
    {
        var client = await SuperAdmin();
        var jpeg = JpegImage(600, 600); // ảnh nhiễu, JPEG chất lượng 100 ≈ 1 MB
        jpeg.Length.Should().BeLessThan(5 * 1024 * 1024);

        var response = await client.PostAsync($"/api/v1/users/{CandidateId}/avatar", FileForm(jpeg, "anh.jpg", "image/jpeg"));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var url = (await DataAsync(response)).GetString()!;
        url.Should().MatchRegex($@"^/uploads/avatars/{CandidateId}/avatar_\d{{14}}\.png$");
        var path = PhysicalPath(url);
        try
        {
            File.Exists(path).Should().BeTrue();
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    // USER-IT-026
    [Fact]
    public async Task TaiAnh_KhongCoFile_TraVe400()
    {
        var client = await SuperAdmin();

        var empty = await client.PostAsync($"/api/v1/users/{CandidateId}/avatar", FileForm([], "rong.jpg", "image/jpeg"));
        await ShouldFailAsync(empty, HttpStatusCode.BadRequest, "INVALID_FILE");

        var noFile = await client.PostAsync($"/api/v1/users/{CandidateId}/avatar",
            new MultipartFormDataContent { { new StringContent("x"), "other" } });
        noFile.StatusCode.Should().Be(HttpStatusCode.BadRequest, await noFile.Content.ReadAsStringAsync());
    }

    // USER-IT-027
    [Fact]
    public async Task TaiAnh_KhongPhaiAnh_TraVe400()
    {
        var client = await SuperAdmin();
        var pdf = "%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << >>\n%%EOF"u8.ToArray();

        var response = await client.PostAsync($"/api/v1/users/{CandidateId}/avatar", FileForm(pdf, "anh.jpg", "image/jpeg"));

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "INVALID_IMAGE");
        (await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == CandidateId))).AvatarUrl.Should().BeNull();
    }

    // USER-IT-028
    [Fact]
    public async Task TaiAnh_Vuot5MB_TraVe413()
    {
        var client = await SuperAdmin();
        var big = new byte[6 * 1024 * 1024];
        new Random(1).NextBytes(big);

        var response = await client.PostAsync($"/api/v1/users/{CandidateId}/avatar", FileForm(big, "lon.jpg", "image/jpeg"));

        response.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge, await response.Content.ReadAsStringAsync());
    }

    // ───────────── GET /users/{id}/roles ─────────────

    // USER-IT-029
    [Fact]
    public async Task LayVaiTro_HopLe_TraVe200()
    {
        var client = await SuperAdmin();

        var response = await client.GetAsync($"/api/v1/users/{EmployerUserId}/roles");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await DataAsync(response)).EnumerateArray().Select(e => e.GetInt32()).Should().Equal(await RoleIdAsync(TestRoles.Employer));
    }

    // USER-IT-030
    [Fact]
    public async Task LayVaiTro_KhongTonTai_TraVe404()
    {
        var client = await SuperAdmin();

        await ShouldFailAsync(await client.GetAsync("/api/v1/users/99999/roles"), HttpStatusCode.NotFound, "USER_NOT_FOUND");
    }

    // USER-IT-031
    [Fact]
    public async Task LayVaiTro_UngVien_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        await ShouldFailAsync(await client.GetAsync($"/api/v1/users/{OtherUserId}/roles"), HttpStatusCode.Forbidden);
    }

    // ───────────── PUT /users/{id}/roles ─────────────

    // USER-IT-036
    [Fact]
    public async Task GanVaiTro_DanhSachRong_TraVe400()
    {
        var client = await SuperAdmin();

        var response = await client.PutAsJsonAsync($"/api/v1/users/{OtherUserId}/roles", Array.Empty<int>());

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        (await AuthTestSupport.ErrorFieldsAsync(response)).Should().Contain("RoleIds");
    }

    // ───────────── GET /users/{id}/permissions-summary ─────────────

    // USER-IT-037
    [Fact]
    public async Task TongHopQuyen_HopLe_BoQuaVaiTroTat()
    {
        const string inactiveRole = "IT Vai trò đã tắt USER-IT-037";
        var inactiveRoleId = await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.EnsureRoleWithPermissionsAsync(db, inactiveRole, 5, "reports:view", "system:config");
            var role = await db.Roles.SingleAsync(r => r.Name == inactiveRole);
            role.IsActive = false;
            db.UserRoles.Add(new UserRole { UserId = EmployerUserId, RoleId = role.Id });
            await db.SaveChangesAsync();
            return role.Id;
        });
        try
        {
            var (activeCodes, inactiveOnlyCodes) = await _factory.WithDbAsync(async db =>
            {
                var employerRoleId = await db.Roles.Where(r => r.Name == TestRoles.Employer).Select(r => r.Id).FirstAsync();
                var active = await db.RolePermissions.Where(rp => rp.RoleId == employerRoleId).Select(rp => rp.Permission.Code).ToListAsync();
                var inactive = await db.RolePermissions.Where(rp => rp.RoleId == inactiveRoleId).Select(rp => rp.Permission.Code).ToListAsync();
                return (active, inactive.Except(active).ToList());
            });
            var client = await SuperAdmin();

            var response = await client.GetAsync($"/api/v1/users/{EmployerUserId}/permissions-summary");

            response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            var items = (await DataAsync(response)).EnumerateArray().ToList();
            items.Select(i => i.GetProperty("permissionCode").GetString()).Should().BeEquivalentTo(activeCodes);
            items.Select(i => i.GetProperty("permissionCode").GetString()).Should().NotContain(inactiveOnlyCodes);
            items.Should().OnlyContain(i => i.GetProperty("grantedByRoles").EnumerateArray().Select(r => r.GetString()).SequenceEqual(new[] { TestRoles.Employer }));
        }
        finally
        {
            await _factory.WithDbAsync(async db =>
            {
                db.UserRoles.RemoveRange(db.UserRoles.Where(ur => ur.RoleId == inactiveRoleId));
                db.RolePermissions.RemoveRange(db.RolePermissions.Where(rp => rp.RoleId == inactiveRoleId));
                db.Roles.RemoveRange(db.Roles.Where(r => r.Id == inactiveRoleId));
                await db.SaveChangesAsync();
            });
        }
    }

    // USER-IT-038
    [Fact]
    public async Task TongHopQuyen_KhongTonTai_TraVe404()
    {
        var client = await SuperAdmin();

        await ShouldFailAsync(await client.GetAsync("/api/v1/users/99999/permissions-summary"), HttpStatusCode.NotFound, "USER_NOT_FOUND");
    }

    // USER-IT-039
    [Fact]
    public async Task TongHopQuyen_NhaTuyenDung_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(EmployerUserId);

        await ShouldFailAsync(await client.GetAsync($"/api/v1/users/{OtherUserId}/permissions-summary"), HttpStatusCode.Forbidden);
    }

    // ───────────── GET/PUT /users/{id}/direct-permissions ─────────────

    private Task<List<int>> PermissionIdsAsync(params string[] codes)
    {
        var list = codes.ToList();
        return _factory.WithDbAsync(db => db.Permissions.Where(p => list.Contains(p.Code)).OrderBy(p => p.Id).Select(p => p.Id).ToListAsync());
    }

    // USER-IT-040
    [Fact]
    public async Task LayQuyenTrucTiep_HopLe_TraVe200()
    {
        var permissionId = (await PermissionIdsAsync("reports:view")).Single();
        await _factory.WithDbAsync(async db =>
        {
            db.UserPermissions.RemoveRange(db.UserPermissions.Where(up => up.UserId == OtherUserId));
            db.UserPermissions.Add(new UserPermission { UserId = OtherUserId, PermissionId = permissionId, DataScope = DataScope.ALL, IsCustom = true });
            await db.SaveChangesAsync();
        });
        var client = await SuperAdmin();

        var response = await client.GetAsync($"/api/v1/users/{OtherUserId}/direct-permissions");

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var item = (await DataAsync(response)).EnumerateArray().Should().ContainSingle().Subject;
        item.GetProperty("permissionId").GetInt32().Should().Be(permissionId);
        item.GetProperty("dataScope").GetString().Should().Be("ALL");
    }

    // USER-IT-041
    [Fact]
    public async Task LayQuyenTrucTiep_KhongDuQuyen_TraVe403Va401()
    {
        var candidate = await _factory.CreateClientForUserAsync(CandidateId);
        await ShouldFailAsync(await candidate.GetAsync($"/api/v1/users/{OtherUserId}/direct-permissions"), HttpStatusCode.Forbidden);

        var anonymous = _factory.CreateAnonymousClient();
        (await anonymous.GetAsync($"/api/v1/users/{OtherUserId}/direct-permissions")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // USER-IT-042
    [Fact]
    public async Task GanQuyenTrucTiep_SuperAdmin_TraVe200()
    {
        var ids = await PermissionIdsAsync("reports:view", "jobs:view");
        ids.Should().HaveCount(2);
        var client = await SuperAdmin();

        var response = await client.PutAsJsonAsync($"/api/v1/users/{OtherUserId}/direct-permissions",
            ids.Select(id => new { permissionId = id, dataScope = "ALL" }));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var rows = await _factory.WithDbAsync(db => db.UserPermissions.AsNoTracking().Where(up => up.UserId == OtherUserId).ToListAsync());
        rows.Select(r => r.PermissionId).Should().BeEquivalentTo(ids);
        rows.Should().OnlyContain(r => r.IsCustom);
    }

    // USER-IT-043
    [Fact]
    public async Task GanQuyenTrucTiep_KhongPhaiSuperAdmin_TraVe403()
    {
        const int assignerId = 840;
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.EnsureRoleWithPermissionsAsync(db, RoleAssignerRole, 2, "user-role:view", "user-role:assign");
            await TestDatabaseHelper.CreateUserAsync(db, assignerId, "assigner840@example.com", RoleAssignerRole);
        });
        var ids = await PermissionIdsAsync("reports:view");
        var client = await _factory.CreateClientForUserAsync(assignerId);

        var response = await client.PutAsJsonAsync($"/api/v1/users/{OtherUserId}/direct-permissions",
            ids.Select(id => new { permissionId = id, dataScope = "ALL" }));

        await ShouldFailAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN");
        (await _factory.WithDbAsync(db => db.UserPermissions.AnyAsync(up => up.UserId == OtherUserId && up.IsCustom))).Should().BeFalse();
    }

    // USER-IT-044
    [Fact]
    public async Task GanQuyenTrucTiep_KhongTonTai_TraVe404()
    {
        var client = await SuperAdmin();

        var response = await client.PutAsJsonAsync("/api/v1/users/99999/direct-permissions", Array.Empty<object>());

        await ShouldFailAsync(response, HttpStatusCode.NotFound, "USER_NOT_FOUND");
    }

    // ───────────── GET /users/me/export-data ─────────────

    // USER-IT-045
    [Fact]
    public async Task XuatDuLieu_UngVien_TraVeDuLieuCuaMinh()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateEmployerAsync(db, 850, 850, TestDatabaseHelper.DefaultCompanyId);
            db.Jobs.Add(TestDatabaseHelper.NewJob(850, TestDatabaseHelper.DefaultCompanyId, 850, "Lập trình viên .NET"));
            await db.SaveChangesAsync();
            // Dữ liệu của người khác không được lẫn vào
            db.Candidates.Add(new Candidate { Id = OtherUserId, FullName = "Người khác" });
            var myCv = new CandidateCv { CandidateId = CandidateId, CvTitle = "CV của tôi", FileUrl = "/uploads/cvs/me.pdf" };
            var otherCv = new CandidateCv { CandidateId = OtherUserId, CvTitle = "CV người khác", FileUrl = "/uploads/cvs/other.pdf" };
            db.CandidateCvs.AddRange(myCv, otherCv);
            await db.SaveChangesAsync();
            db.Applications.Add(new HR.Domain.Entities.Application { JobId = 850, CandidateId = CandidateId, CandidateCvId = myCv.Id, Status = ApplicationStatus.APPLIED });
            db.Applications.Add(new HR.Domain.Entities.Application { JobId = 850, CandidateId = OtherUserId, CandidateCvId = otherCv.Id, Status = ApplicationStatus.APPLIED });
            db.SavedJobs.Add(new SavedJob { CandidateId = CandidateId, JobId = 850 });
            await db.SaveChangesAsync();
        });
        var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.GetAsync("/api/v1/users/me/export-data");

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var data = await DataAsync(response);
        data.GetProperty("userId").GetInt32().Should().Be(CandidateId);
        data.GetProperty("applications").GetArrayLength().Should().Be(1);
        data.GetProperty("savedJobs").GetArrayLength().Should().Be(1);
        data.GetProperty("legalNotice").GetString().Should().Contain("13/2023");
    }

    // USER-IT-046
    [Fact]
    public async Task XuatDuLieu_ChuaDangNhap_TraVe401()
    {
        (await _factory.CreateAnonymousClient().GetAsync("/api/v1/users/me/export-data")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // USER-IT-047
    [Fact]
    public async Task XuatDuLieu_DaAnDanh_TraVe404()
    {
        var client = await _factory.CreateClientForUserAsync(CandidateId); // header test vẫn còn hiệu lực sau khi ẩn danh
        await _factory.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == CandidateId);
            user.DeletedAt = DateTime.Now;
            user.IsActive = false;
            await db.SaveChangesAsync();
        });

        await ShouldFailAsync(await client.GetAsync("/api/v1/users/me/export-data"), HttpStatusCode.NotFound, "NOT_FOUND");
    }

    // ───────────── POST /users/me/anonymize ─────────────

    // USER-IT-048
    [Fact]
    public async Task AnDanh_UngVien_XoaDinhDanhVaDaPhien()
    {
        const int id = 860;
        var (bearer, _, email) = await LoginRealAsync(id, TestRoles.Candidate);
        var cvUrl = $"/uploads/cvs/it-{id}.pdf";
        var avatarUrl = $"/uploads/avatars/{id}/avatar.png";
        foreach (var url in new[] { cvUrl, avatarUrl })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PhysicalPath(url))!);
            await File.WriteAllTextAsync(PhysicalPath(url), "du-lieu-ca-nhan");
        }
        await _factory.WithDbAsync(async db =>
        {
            db.Candidates.Add(new Candidate { Id = id, FullName = "Ứng viên JWT" });
            var user = await db.Users.SingleAsync(u => u.Id == id);
            user.AvatarUrl = avatarUrl;
            await db.SaveChangesAsync();
            db.CandidateCvs.Add(new CandidateCv { CandidateId = id, CvTitle = "CV", FileUrl = cvUrl });
            await db.SaveChangesAsync();
        });

        var response = await bearer.PostAsync("/api/v1/users/me/anonymize", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var login = await AuthTestSupport.AnonymousClient(_factory).PostAsJsonAsync("/api/v1/auth/login", new { email, password = AuthTestSupport.Password });
        await ShouldFailAsync(login, HttpStatusCode.BadRequest, "AUTH_INVALID_CREDENTIALS");
        (await bearer.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _factory.WithDbAsync(db => db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == email))).Should().BeFalse();
    }

    // USER-IT-050
    [Fact]
    public async Task AnDanh_ChuaDangNhap_TraVe401()
    {
        (await _factory.CreateAnonymousClient().PostAsync("/api/v1/users/me/anonymize", null)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
