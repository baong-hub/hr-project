using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Sessions;
using HR.Application.Common.Models;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HR.IntegrationTests.Authentication.AuthTestSupport;

namespace HR.IntegrationTests.Authentication;

/// <summary>Quản lý phiên đăng nhập: xem, thu hồi một phiên, thu hồi mọi phiên (AUTH-IT-050…059).</summary>
[Collection(IntegrationTestCollection.Name)]
public class SessionsManagementIntegrationTests : IAsyncLifetime
{
    private const int SuperAdminId = 840;
    private const int CandidateAId = 841;
    private const int CandidateBId = 842;

    private readonly HrApiFactory _factory;
    private readonly string _ip = NextIp();
    private readonly HttpClient _anonymous;

    public SessionsManagementIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
        _anonymous = AnonymousClient(factory, _ip);
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await CreateUserWithPasswordAsync(_factory, SuperAdminId, "sa840@example.com", TestRoles.SuperAdmin);
        await CreateUserWithPasswordAsync(_factory, CandidateAId, "alpha.sess@example.com", TestRoles.Candidate);
        await CreateUserWithPasswordAsync(_factory, CandidateBId, "beta.sess@example.com", TestRoles.Candidate);
    }

    public Task DisposeAsync()
    {
        _anonymous.Dispose();
        return Task.CompletedTask;
    }

    private static async Task<List<UserSessionDto>> GetSessionsAsync(HttpClient client, string query = "")
    {
        var response = await client.GetAsync("/api/v1/auth/sessions" + query);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<List<UserSessionDto>>>())!.Data!;
    }

    private Task<List<string>> SessionIdsOfAsync(int userId) =>
        _factory.WithDbAsync(db => db.UserSessions.Where(s => s.UserId == userId).OrderBy(s => s.Id).Select(s => s.SessionId).ToListAsync());

    // AUTH-IT-050
    [Fact]
    public async Task LayPhien_Admin_TraVeDanhSachLocDung()
    {
        var adminLogin = await LoginAsync(_anonymous, "sa840@example.com");
        await LoginAsync(_anonymous, "alpha.sess@example.com");
        await LoginAsync(_anonymous, "beta.sess@example.com");
        var adminSessionId = (await SessionIdsOfAsync(SuperAdminId)).Single();
        using var admin = BearerClient(_factory, adminLogin.AccessToken, _ip);

        var all = await GetSessionsAsync(admin);
        all.Select(s => s.UserId).Should().BeEquivalentTo([SuperAdminId, CandidateAId, CandidateBId]);
        all.Should().ContainSingle(s => s.IsCurrentSession).Which.SessionId.Should().Be(adminSessionId);

        var byUser = await GetSessionsAsync(admin, $"?userId={CandidateAId}");
        byUser.Should().ContainSingle().Which.UserId.Should().Be(CandidateAId);

        var bySearch = await GetSessionsAsync(admin, "?search=beta.sess");
        bySearch.Should().ContainSingle().Which.UserId.Should().Be(CandidateBId);
    }

    // AUTH-IT-051
    [Fact]
    public async Task LayPhien_UngVien_TraVe403()
    {
        using var candidate = await _factory.CreateClientForUserAsync(CandidateAId);

        (await candidate.GetAsync("/api/v1/auth/sessions")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // AUTH-IT-052
    [Fact]
    public async Task LayPhien_ChuaDangNhap_TraVe401()
    {
        (await _anonymous.GetAsync("/api/v1/auth/sessions")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // AUTH-IT-053
    [Fact]
    public async Task ThuHoiPhien_Admin_TraVe200VaTokenBiTuChoi()
    {
        var login = await LoginAsync(_anonymous, "alpha.sess@example.com");
        using var candidate = BearerClient(_factory, login.AccessToken, _ip);
        (await candidate.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var sessionId = (await SessionIdsOfAsync(CandidateAId)).Single();
        using var admin = await _factory.CreateClientForUserAsync(SuperAdminId);

        var response = await admin.DeleteAsync($"/api/v1/auth/sessions/{sessionId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();
        (await candidate.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var session = await _factory.WithDbAsync(db => db.UserSessions.AsNoTracking().SingleAsync(s => s.SessionId == sessionId));
        session.IsRevoked.Should().BeTrue();
        session.RevokedBy.Should().Be(SuperAdminId);
    }

    // AUTH-IT-054 [BUG-AUTH-11]
    [Fact]
    public async Task ThuHoiPhien_KhongTonTai_TraVe404()
    {
        using var admin = await _factory.CreateClientForUserAsync(SuperAdminId);

        var response = await admin.DeleteAsync("/api/v1/auth/sessions/khong-co");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("SESSION_NOT_FOUND");
    }

    // AUTH-IT-055
    [Fact]
    public async Task ThuHoiPhien_UngVien_TraVe403()
    {
        await LoginAsync(_anonymous, "beta.sess@example.com");
        var sessionId = (await SessionIdsOfAsync(CandidateBId)).Single();
        using var candidate = await _factory.CreateClientForUserAsync(CandidateAId);

        (await candidate.DeleteAsync($"/api/v1/auth/sessions/{sessionId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.UserSessions.AnyAsync(s => s.SessionId == sessionId && s.IsRevoked))).Should().BeFalse();
    }

    // AUTH-IT-057
    [Fact]
    public async Task ThuHoiMoiPhien_Admin_TraVeSoPhienDaThuHoi()
    {
        var first = await LoginAsync(_anonymous, "alpha.sess@example.com");
        var second = await LoginAsync(_anonymous, "alpha.sess@example.com");
        using var admin = await _factory.CreateClientForUserAsync(SuperAdminId);

        var response = await admin.DeleteAsync($"/api/v1/auth/sessions/user/{CandidateAId}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<int>>())!.Data.Should().Be(2);
        foreach (var token in new[] { first.AccessToken, second.AccessToken })
        {
            using var client = BearerClient(_factory, token, _ip);
            (await client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }

    // AUTH-IT-058
    [Fact]
    public async Task ThuHoiMoiPhien_NgoaiTruPhienHienTai_GiuPhienDangDung()
    {
        var current = await LoginAsync(_anonymous, "sa840@example.com");
        var other = await LoginAsync(_anonymous, "sa840@example.com");
        using var currentClient = BearerClient(_factory, current.AccessToken, _ip);
        using var otherClient = BearerClient(_factory, other.AccessToken, _ip);

        var response = await currentClient.DeleteAsync($"/api/v1/auth/sessions/user/{SuperAdminId}?exceptCurrent=true");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<int>>())!.Data.Should().Be(1);
        (await currentClient.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await otherClient.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // AUTH-IT-059
    [Fact]
    public async Task ThuHoiMoiPhien_UngVien_TraVe403()
    {
        await LoginAsync(_anonymous, "beta.sess@example.com");
        using var candidate = await _factory.CreateClientForUserAsync(CandidateAId);

        (await candidate.DeleteAsync($"/api/v1/auth/sessions/user/{CandidateBId}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.UserSessions.AnyAsync(s => s.UserId == CandidateBId && s.IsRevoked))).Should().BeFalse();
    }
}
