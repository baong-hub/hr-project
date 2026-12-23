using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Dtos;
using HR.Application.Auth.Queries.GetAuthorizedMenus;
using HR.Application.Common.Helpers;
using HR.Application.Common.Models;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HR.IntegrationTests.Authentication.AuthTestSupport;

namespace HR.IntegrationTests.Authentication;

/// <summary>Menu theo quyền (/auth/menus) và thông tin tài khoản hiện tại (/auth/me) — AUTH-IT-044…049.</summary>
[Collection(IntegrationTestCollection.Name)]
public class AuthMenusMeIntegrationTests : IAsyncLifetime
{
    private const int SuperAdminId = 830;
    private const int CandidateId = 831;

    private readonly HrApiFactory _factory;
    private readonly string _ip = NextIp();

    public AuthMenusMeIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateUserAsync(db, SuperAdminId, "sa830@example.com", TestRoles.SuperAdmin));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static IEnumerable<MenuDto> Flatten(IEnumerable<MenuDto> menus) =>
        menus.SelectMany(m => new[] { m }.Concat(Flatten(m.Children)));

    private static async Task<List<MenuDto>> GetMenusAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/auth/menus");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return Flatten((await response.Content.ReadFromJsonAsync<ApiResponse<List<MenuDto>>>())!.Data!).ToList();
    }

    // AUTH-IT-044
    [Fact]
    public async Task LayMenu_UngVien_ChiThayMenuDuocPhep()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCandidateAsync(db, CandidateId));

        // Kỳ vọng tính từ menu do DataSeeder tạo: menu gắn quyền mà ứng viên có + toàn bộ menu cha
        var (expected, adminOnly) = await _factory.WithDbAsync(async db =>
        {
            var permissionIds = await db.UserPermissions.Where(up => up.UserId == CandidateId).Select(up => up.PermissionId).ToListAsync();
            var menus = await db.Menus.AsNoTracking().Include(m => m.Permissions).ToListAsync();
            var byId = menus.ToDictionary(m => m.Id);
            var allowed = new HashSet<int>();
            foreach (var menu in menus.Where(m => m.Permissions.Any(p => permissionIds.Contains(p.Id))))
            {
                for (var current = menu; current != null; current = current.ParentId.HasValue ? byId.GetValueOrDefault(current.ParentId.Value) : null)
                {
                    allowed.Add(current.Id);
                }
            }
            var adminMenus = menus.Where(m => m.Permissions.Any(p => p.Code.StartsWith("user:")) && !allowed.Contains(m.Id))
                .Select(m => m.Id).ToList();
            return (allowed, adminMenus);
        });
        expected.Should().NotBeEmpty("ứng viên phải có ít nhất một menu (Việc làm đã lưu, Hồ sơ…)");

        using var client = await _factory.CreateClientForUserAsync(CandidateId);
        var ids = (await GetMenusAsync(client)).Select(m => m.Id).ToList();

        ids.Should().BeEquivalentTo(expected);
        ids.Should().NotIntersectWith(adminOnly, "menu quản trị người dùng không được hiện cho ứng viên");
    }

    // AUTH-IT-045
    [Fact]
    public async Task LayMenu_SuperAdmin_ThayToanBo()
    {
        var activeMenuIds = await _factory.WithDbAsync(db => db.Menus.Where(m => m.IsActive).Select(m => m.Id).ToListAsync());
        activeMenuIds.Should().NotBeEmpty();

        using var client = await _factory.CreateClientForUserAsync(SuperAdminId);
        var ids = (await GetMenusAsync(client)).Select(m => m.Id).ToList();

        ids.Should().Contain(activeMenuIds);
        ids.Should().OnlyHaveUniqueItems();
    }

    // AUTH-IT-046
    [Fact]
    public async Task LayMenu_ChuaDangNhap_TraVe401()
    {
        using var client = AnonymousClient(_factory, _ip);

        (await client.GetAsync("/api/v1/auth/menus")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // AUTH-IT-048
    [Fact]
    public async Task ThongTinToi_NhaTuyenDung_TraVeThongTinCongTyVaQuyen()
    {
        await _factory.WithDbAsync(async db =>
        {
            var company = await TestDatabaseHelper.CreateCompanyAsync(db, 60, "Công ty Me");
            company.Logo = "https://cdn.example.com/logo-me.png";
            company.LogoUrl = null;
            await db.SaveChangesAsync();
            await TestDatabaseHelper.CreateEmployerAsync(db, 832, 832, 60);
        });
        var expectedPermissions = await _factory.WithDbAsync(async db =>
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == 832);
            return await db.GetEffectivePermissionCodesAsync(user, default);
        });

        using var client = await _factory.CreateClientForUserAsync(832);
        var response = await client.GetAsync("/api/v1/auth/me");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var me = (await response.Content.ReadFromJsonAsync<ApiResponse<UserInfoDto>>())!.Data!;
        me.Id.Should().Be(832);
        me.Role.Should().Be(TestRoles.Employer);
        me.CompanyId.Should().Be(60);
        me.CompanyName.Should().Be("Công ty Me");
        me.CompanyLogoUrl.Should().Be("https://cdn.example.com/logo-me.png");
        expectedPermissions.Should().NotBeEmpty();
        me.Permissions.Should().BeEquivalentTo(expectedPermissions);
    }

    // AUTH-IT-049
    [Fact]
    public async Task ThongTinToi_PhienDaBiThuHoi_TraVe401()
    {
        await CreateUserWithPasswordAsync(_factory, 833, "me.revoked@example.com", TestRoles.Candidate);
        using var anonymous = AnonymousClient(_factory, _ip);
        var login = await LoginAsync(anonymous, "me.revoked@example.com");
        using var candidate = BearerClient(_factory, login.AccessToken, _ip);
        (await candidate.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        var sessionId = await _factory.WithDbAsync(db => db.UserSessions.Where(s => s.UserId == 833).Select(s => s.SessionId).SingleAsync());
        using var admin = await _factory.CreateClientForUserAsync(SuperAdminId);
        (await admin.DeleteAsync($"/api/v1/auth/sessions/{sessionId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await candidate.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
