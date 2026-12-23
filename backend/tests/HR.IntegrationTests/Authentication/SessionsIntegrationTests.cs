using System;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Authentication;

/// <summary>Thu hồi phiên đăng nhập của người khác phải tôn trọng cấp vai trò (kiểm thử lại BUG-AUTH-07).</summary>
[Collection(IntegrationTestCollection.Name)]
public class SessionsIntegrationTests : IAsyncLifetime
{
    private const int SuperAdminId = 700;
    private const int BranchAdminId = 701;

    private readonly HrApiFactory _factory;

    public SessionsIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.EnsureBranchAdminRoleAsync(db);
            await TestDatabaseHelper.CreateUserAsync(db, SuperAdminId, "sa700@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateUserAsync(db, BranchAdminId, "branch701@example.com", TestRoles.BranchAdmin);
            db.UserSessions.Add(new UserSession
            {
                SessionId = "sa-session-700",
                UserId = SuperAdminId,
                RefreshToken = "rt-sa-700",
                ExpiresAt = DateTime.Now.AddDays(1),
                LastActiveAt = DateTime.Now,
            });
            await db.SaveChangesAsync();
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task<bool> SuperAdminSessionRevokedAsync() =>
        _factory.WithDbAsync(db => db.UserSessions.Where(s => s.SessionId == "sa-session-700").Select(s => s.IsRevoked).SingleAsync());

    // AUTH-IT-056
    [Fact]
    public async Task RevokeSession_PhienNguoiCapCaoHon_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(BranchAdminId);

        var response = await client.DeleteAsync("/api/v1/auth/sessions/sa-session-700");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("FORBIDDEN"); // middleware trả mã chung cho ForbiddenException (ROLE_LEVEL_INVALID)
        (await SuperAdminSessionRevokedAsync()).Should().BeFalse();
    }

    // AUTH-IT-060
    [Fact]
    public async Task RevokeAllSessions_UserCapCaoHon_TraVe403()
    {
        var client = await _factory.CreateClientForUserAsync(BranchAdminId);

        var response = await client.DeleteAsync($"/api/v1/auth/sessions/user/{SuperAdminId}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SuperAdminSessionRevokedAsync()).Should().BeFalse();
    }
}
