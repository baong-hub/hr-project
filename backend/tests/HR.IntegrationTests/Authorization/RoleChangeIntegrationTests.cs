using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.Login;
using HR.Application.Auth.Dtos;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.UserRoles;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HR.IntegrationTests.Authorization;

/// <summary>
/// RBAC khi quyền thay đổi: access token cũ bị từ chối ngay (tránh "không thu hồi quyền khi User đổi vai trò")
/// với header X-Auth-Reason: permissions-changed; refresh token vẫn dùng được nên client nhận quyền mới mà
/// KHÔNG phải đăng nhập lại, mọi thay đổi được ghi audit log, và tôn trọng phân cấp vai trò.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class RoleChangeIntegrationTests : IAsyncLifetime
{
    private const int AdminUserId = 9101;
    private const int MemberUserId = 9102;
    private const string MemberEmail = "role_change_member@example.com";
    private const string MemberPassword = "Password123";

    private readonly HrApiFactory _factory;

    public RoleChangeIntegrationTests(HrApiFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, AdminUserId, "role_change_admin@example.com", TestRoles.SuperAdmin);
            var member = await TestDatabaseHelper.CreateUserAsync(db, MemberUserId, MemberEmail, TestRoles.Candidate);
            using var scope = _factory.Services.CreateScope();
            member.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(MemberPassword);
            await db.SaveChangesAsync();
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AssignUserRoles_DoiVaiTro_TokenCuBiTuChoiVaRefreshNhanQuyenMoiKhongCanDangNhapLai()
    {
        // Arrange: thành viên đăng nhập thật (JWT) với vai trò Ứng viên
        var oldLogin = await LoginAsync();
        oldLogin.User.Permissions.Should().NotContain("jobs:create");
        using var memberClient = BearerClient(oldLogin.AccessToken);
        (await memberClient.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        var employerRoleId = await RoleIdAsync(TestRoles.Employer);
        using var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        // Act: quản trị đổi vai trò Ứng viên -> Nhà tuyển dụng
        var response = await admin.PutAsJsonAsync($"/api/v1/users/{MemberUserId}/roles", new[] { employerRoleId });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var stale = await memberClient.GetAsync("/api/v1/auth/me");
        stale.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "token mang quyền của vai trò cũ phải bị từ chối ngay");
        stale.Headers.GetValues("X-Auth-Reason").Should().ContainSingle().Which.Should().Be("permissions-changed");

        // Không đăng nhập lại: refresh token cũ vẫn hợp lệ, token mới mang quyền mới, cùng phiên (sid)
        var refreshed = await RefreshAsync(oldLogin.RefreshToken);
        refreshed.User.Role.Should().Be(TestRoles.Employer, "vai trò chính (users.role_id) phải theo danh sách vai trò mới");
        refreshed.User.Permissions.Should().Contain("jobs:create").And.NotContain("applications:create");
        using var refreshedClient = BearerClient(refreshed.AccessToken);
        (await refreshedClient.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _factory.WithDbAsync(db => db.UserSessions.CountAsync(s => s.UserId == MemberUserId && !s.IsRevoked)))
            .Should().Be(1, "vẫn là phiên đăng nhập cũ, không tạo phiên mới");
    }

    [Fact]
    public async Task AssignUserRoles_DoiVaiTro_GhiAuditLogGanVaThuHoi()
    {
        // Arrange
        var employerRoleId = await RoleIdAsync(TestRoles.Employer);
        var candidateRoleId = await RoleIdAsync(TestRoles.Candidate);
        using var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        // Act
        (await admin.PutAsJsonAsync($"/api/v1/users/{MemberUserId}/roles", new[] { employerRoleId }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Assert: ai gán vai trò gì, cho ai
        var logs = await _factory.WithDbAsync(db => db.RoleChangeLogs.AsNoTracking()
            .Where(l => l.NewValue!.Contains(MemberEmail) || l.OldValue!.Contains(MemberEmail)).ToListAsync());
        logs.Should().Contain(l => l.RoleId == employerRoleId && l.Action == RoleChangeAction.USER_ASSIGNED && l.UserId == AdminUserId);
        logs.Should().Contain(l => l.RoleId == candidateRoleId && l.Action == RoleChangeAction.USER_REVOKED && l.UserId == AdminUserId);
    }

    [Fact]
    public async Task AssignRolePermissions_ThuHoiQuyenCuaVaiTro_ThanhVienRefreshLaMatQuyenKhongCanDangNhapLai()
    {
        // Arrange: vai trò tuỳ chỉnh cấp 3 có quyền xem báo cáo, gán cho thành viên
        var reportsView = await _factory.WithDbAsync(db => db.Permissions.Where(p => p.Code == "reports:view").Select(p => p.Id).FirstAsync());
        var roleId = await _factory.WithDbAsync(async db =>
        {
            var level = await db.RoleLevels.FirstAsync(l => l.Level == 2);
            var role = new Role { Name = "Kiểm thử báo cáo", Level = 3, RoleLevelId = level.Id, IsActive = true };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = reportsView, DataScope = DataScope.OWN });
            await db.SaveChangesAsync();
            return role.Id;
        });
        using var admin = await _factory.CreateClientForUserAsync(AdminUserId);
        var candidateRoleId = await RoleIdAsync(TestRoles.Candidate);
        (await admin.PutAsJsonAsync($"/api/v1/users/{MemberUserId}/roles", new[] { candidateRoleId, roleId }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var login = await LoginAsync();
        login.User.Permissions.Should().Contain("reports:view", "quyền của mọi vai trò đang kích hoạt đều vào token");
        using var memberClient = BearerClient(login.AccessToken);

        // Act: gỡ hết quyền của vai trò
        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{roleId}/permissions",
            new AssignRolePermissionsCommand(roleId, []));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await memberClient.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await RefreshAsync(login.RefreshToken)).User.Permissions.Should().NotContain("reports:view");
        (await _factory.WithDbAsync(db => db.RoleChangeLogs.AnyAsync(l => l.RoleId == roleId && l.Action == RoleChangeAction.PERMISSION_REVOKED)))
            .Should().BeTrue();
    }

    [Fact]
    public async Task UpdateRole_VoHieuHoaVaiTro_QuyenCuaVaiTroKhongConTrongTokenMoi()
    {
        // Arrange
        var permissionId = await _factory.WithDbAsync(db => db.Permissions.Where(p => p.Code == "reports:view").Select(p => p.Id).FirstAsync());
        var roleId = await _factory.WithDbAsync(async db =>
        {
            var level = await db.RoleLevels.FirstAsync(l => l.Level == 2);
            var role = new Role { Name = "Vai trò sẽ tắt", Level = 3, RoleLevelId = level.Id, IsActive = true };
            db.Roles.Add(role);
            await db.SaveChangesAsync();
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permissionId, DataScope = DataScope.OWN });
            db.UserRoles.Add(new UserRole { UserId = MemberUserId, RoleId = role.Id });
            await db.SaveChangesAsync();
            return role.Id;
        });
        (await LoginAsync()).User.Permissions.Should().Contain("reports:view");
        using var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        // Act
        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{roleId}",
            new UpdateRoleCommand(roleId, "Vai trò sẽ tắt", 3, null, IsActive: false));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await LoginAsync()).User.Permissions.Should().NotContain("reports:view");
    }

    [Fact]
    public async Task AssignUserRoles_NguoiCapThapDoiVaiTroCuaSuperAdmin_TraVe403()
    {
        // Arrange: tài khoản cấp 2 (Quản lý doanh nghiệp) được cấp quyền gán vai trò
        var actor = new TestUser(9199, "level2_manager@example.com", ["Quản lý thử nghiệm"], MinRoleLevel: 2,
            Permissions: ["user-role:assign"]);
        using var client = _factory.CreateClientAs(actor);
        var candidateRoleId = await RoleIdAsync(TestRoles.Candidate);

        // Act: cố hạ quyền Super Admin xuống Ứng viên
        var response = await client.PutAsJsonAsync($"/api/v1/users/{AdminUserId}/roles", new[] { candidateRoleId });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var adminRoles = await _factory.WithDbAsync(db => db.UserRoles.Where(ur => ur.UserId == AdminUserId).Select(ur => ur.Role.Name).ToListAsync());
        adminRoles.Should().Contain(TestRoles.SuperAdmin);
    }

    [Fact]
    public async Task AssignUserRoles_TuGanVaiTroSuperAdmin_TraVe403()
    {
        // Arrange
        var actor = new TestUser(MemberUserId, MemberEmail, ["Quản lý thử nghiệm"], MinRoleLevel: 2,
            Permissions: ["user-role:assign"]);
        using var client = _factory.CreateClientAs(actor);
        var superAdminRoleId = await RoleIdAsync(TestRoles.SuperAdmin);

        // Act
        var response = await client.PutAsJsonAsync($"/api/v1/users/{MemberUserId}/roles", new[] { superAdminRoleId });

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AssignUsersToRole_GoVaiTroCuoiCungCuaNguoiDung_TraVe409()
    {
        // Arrange
        var candidateRoleId = await RoleIdAsync(TestRoles.Candidate);
        using var admin = await _factory.CreateClientForUserAsync(AdminUserId);

        // Act: danh sách thành viên mới của vai trò Ứng viên không còn thành viên này
        var response = await admin.PutAsJsonAsync($"/api/v1/roles/{candidateRoleId}/users", System.Array.Empty<int>());

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    private async Task<LoginResultDto> LoginAsync()
    {
        using var client = _factory.CreateAnonymousClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand(MemberEmail, MemberPassword));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>())!.Data!;
    }

    private async Task<LoginResultDto> RefreshAsync(string refreshToken)
    {
        using var client = _factory.CreateAnonymousClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken });
        response.StatusCode.Should().Be(HttpStatusCode.OK, "refresh token không bị thu hồi khi quyền thay đổi");
        return (await response.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>())!.Data!;
    }

    private HttpClient BearerClient(string accessToken)
    {
        var client = _factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private Task<int> RoleIdAsync(string name) =>
        _factory.WithDbAsync(db => db.Roles.Where(r => r.Name == name).Select(r => r.Id).FirstAsync());
}
