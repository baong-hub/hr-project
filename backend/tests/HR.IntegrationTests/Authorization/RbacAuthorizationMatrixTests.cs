using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using FluentAssertions;
using HR.IntegrationTests.Common;
using Xunit;

namespace HR.IntegrationTests.Authorization;

/// <summary>
/// Ma trận phân quyền RBAC chạy qua pipeline HTTP thật (Authentication -> PermissionPolicyProvider ->
/// PermissionAuthorizationHandler) với quyền lấy từ DataSeeder: mỗi vai trò có ca ĐƯỢC PHÉP và ca BỊ TỪ CHỐI.
/// Chưa đăng nhập -> 401, đã đăng nhập nhưng thiếu quyền -> 403.
/// </summary>
[Collection(IntegrationTestCollection.Name)]
public class RbacAuthorizationMatrixTests : IAsyncLifetime
{
    public enum Actor { Anonymous, Candidate, Employer, SuperAdmin }

    private const int AdminUserId = 9001;
    private const int CandidateUserId = 9002;
    private const int EmployerUserId = 9003;
    private const int EmployerId = 9003;

    private readonly HrApiFactory _factory;

    public RbacAuthorizationMatrixTests(HrApiFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, AdminUserId, "rbac_admin@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateUserId);
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, EmployerId, TestDatabaseHelper.DefaultCompanyId);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>(endpoint GET, vai trò, có được phép không)</summary>
    public static TheoryData<string, Actor, bool> Matrix => new()
    {
        // Nhật ký audit: chỉ quản trị
        { "/api/v1/log-activities?moduleName=Job&entityId=1", Actor.Anonymous, false },
        { "/api/v1/log-activities?moduleName=Job&entityId=1", Actor.Candidate, false },
        { "/api/v1/log-activities?moduleName=Job&entityId=1", Actor.Employer, false },
        { "/api/v1/log-activities?moduleName=Job&entityId=1", Actor.SuperAdmin, true },

        // Quản trị tài khoản / phân quyền
        { "/api/v1/users", Actor.Anonymous, false },
        { "/api/v1/users", Actor.Candidate, false },
        { "/api/v1/users", Actor.Employer, false },
        { "/api/v1/users", Actor.SuperAdmin, true },
        { "/api/v1/roles", Actor.Candidate, false },
        { "/api/v1/roles", Actor.Employer, false },
        { "/api/v1/roles", Actor.SuperAdmin, true },
        { "/api/v1/permissions/tree", Actor.Employer, false },
        { "/api/v1/permissions/tree", Actor.SuperAdmin, true },

        // Danh sách chi nhánh: trước đây không khai báo phân quyền (ai cũng gọi được)
        { "/api/v1/sites", Actor.Anonymous, false },
        { "/api/v1/sites", Actor.Candidate, false },
        { "/api/v1/sites", Actor.Employer, false },
        { "/api/v1/sites", Actor.SuperAdmin, true },

        // Báo cáo: NTD xem báo cáo của mình, chỉ quản trị xem toàn hệ thống
        { "/api/v1/reports/employer/summary", Actor.Candidate, false },
        { "/api/v1/reports/employer/summary", Actor.Employer, true },
        { "/api/v1/reports/admin/summary", Actor.Employer, false },
        { "/api/v1/reports/admin/summary", Actor.SuperAdmin, true },

        // Khu vực ứng viên
        { "/api/v1/jobs/saved", Actor.Anonymous, false },
        { "/api/v1/jobs/saved", Actor.Candidate, true },
        { "/api/v1/jobs/saved", Actor.Employer, false },
        { "/api/v1/candidates/profile", Actor.Candidate, true },
        { "/api/v1/candidates/profile", Actor.Employer, false },

        // Săn ứng viên (Talent Pool): chỉ NTD
        { "/api/v1/candidates", Actor.Candidate, false },
        { "/api/v1/candidates", Actor.Employer, true },

        // Đã đăng nhập là đủ / endpoint công khai
        { "/api/v1/auth/me", Actor.Anonymous, false },
        { "/api/v1/auth/me", Actor.Candidate, true },
        { "/api/v1/subscriptions/plans", Actor.Anonymous, true },
        // Query riêng: GET /jobs có ResponseCache 30s, tránh dùng chung cache với test khác (test độc lập)
        { "/api/v1/jobs?pageSize=1&source=rbac-matrix", Actor.Anonymous, true },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Get_TheoVaiTro_TraVeDungKetQuaPhanQuyen(string url, Actor actor, bool allowed)
    {
        // Arrange
        using var client = await CreateClientAsync(actor);

        // Act
        var response = await client.GetAsync(url);

        // Assert
        if (allowed)
        {
            response.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized, $"{actor} phải gọi được {url}");
            response.StatusCode.Should().NotBe(HttpStatusCode.Forbidden, $"{actor} phải gọi được {url}");
            ((int)response.StatusCode).Should().BeLessThan(500, $"{url} không được lỗi server");
        }
        else
        {
            var expected = actor == Actor.Anonymous ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
            response.StatusCode.Should().Be(expected, $"{actor} không được gọi {url}");
        }
    }

    private async Task<HttpClient> CreateClientAsync(Actor actor) => actor switch
    {
        Actor.Anonymous => _factory.CreateAnonymousClient(),
        Actor.Candidate => await _factory.CreateClientForUserAsync(CandidateUserId),
        Actor.Employer => await _factory.CreateClientForUserAsync(EmployerUserId),
        Actor.SuperAdmin => await _factory.CreateClientForUserAsync(AdminUserId),
        _ => throw new System.ArgumentOutOfRangeException(nameof(actor)),
    };
}
