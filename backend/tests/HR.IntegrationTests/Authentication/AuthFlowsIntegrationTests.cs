using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.GoogleLogin;
using HR.Application.Auth.Commands.Login;
using HR.Application.Auth.Dtos;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HR.IntegrationTests.Authentication;

/// <summary>Luồng refresh token và đăng nhập Google (kiểm thử lại BUG-AUTH-01, BUG-AUTH-02, BUG-AUTH-09).</summary>
[Collection(IntegrationTestCollection.Name)]
public class AuthFlowsIntegrationTests : IAsyncLifetime
{
    private const string Password = "Password123";

    private readonly HrApiFactory _factory;
    private readonly HttpClient _client;

    public AuthFlowsIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAnonymousClient();
        // IP riêng cho mỗi test (X-Forwarded-For): các ca login/refresh/google ở đây không ăn vào hạn mức AuthLimiter
        // (20 request/phút/IP) của các test khác dùng chung IP mặc định
        _client.DefaultRequestHeaders.Add("X-Forwarded-For", $"198.51.100.{System.Threading.Interlocked.Increment(ref _ipCounter) % 250 + 1}");
    }

    private static int _ipCounter;

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private Task CreateCandidateWithPasswordAsync(int id, string email, bool emailVerified = true) => _factory.WithDbAsync(async db =>
    {
        var user = await TestDatabaseHelper.CreateUserAsync(db, id, email, TestRoles.Candidate);
        using var scope = _factory.Services.CreateScope();
        user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(Password);
        user.IsEmailVerified = emailVerified;
        await db.SaveChangesAsync();
    });

    private async Task<LoginResultDto> LoginAsync(string email)
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand(email, Password));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>())!.Data!;
    }

    private HttpClient BearerClient(string accessToken)
    {
        var client = _factory.CreateAnonymousClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())?.Error?.Code;

    // AUTH-IT-014 [BUG-AUTH-10]
    [Fact]
    public async Task Login_TaiKhoanDaXoaMem_TraVe400InvalidCredentials()
    {
        await CreateCandidateWithPasswordAsync(30, "deleted@example.com");
        await _factory.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == 30);
            user.DeletedAt = System.DateTime.Now;
            user.IsActive = true;
            await db.SaveChangesAsync();
        });

        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand("deleted@example.com", Password));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("AUTH_INVALID_CREDENTIALS");
        await _factory.WithDbAsync(async db => (await db.UserSessions.CountAsync(s => s.UserId == 30)).Should().Be(0));
    }

    // AUTH-IT-032 [BUG-AUTH-03]
    [Fact]
    public async Task ResetPassword_TokenKhongCoHan_TraVe400InvalidToken()
    {
        await CreateCandidateWithPasswordAsync(31, "nohan@example.com");
        await _factory.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == 31);
            user.PasswordResetToken = HR.Application.Common.Security.TokenHasher.Hash("TOKEN-CU");
            user.PasswordResetTokenExpiresAt = null;
            await db.SaveChangesAsync();
        });

        var response = await _client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new HR.Application.Auth.Commands.ResetPasswordWithToken.ResetPasswordWithTokenCommand("nohan@example.com", "TOKEN-CU", "NewPassword123!"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_TOKEN");
        // Mật khẩu cũ vẫn đăng nhập được
        await LoginAsync("nohan@example.com");
    }

    // AUTH-IT-019
    [Fact]
    public async Task Refresh_DungLaiTokenDaXoay_ThuHoiMoiPhien()
    {
        await CreateCandidateWithPasswordAsync(601, "reuse@example.com");
        var login = await LoginAsync("reuse@example.com");
        var r1 = login.RefreshToken;

        var rotated = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = r1 });
        rotated.StatusCode.Should().Be(HttpStatusCode.OK);
        var second = (await rotated.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>())!.Data!;

        // Dùng lại R1 (đã xoay) => phát hiện dùng lại: thu hồi mọi phiên và refresh token của user
        var reuse = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = r1 });
        reuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(reuse)).Should().Be("AUTH_INVALID_REFRESH_TOKEN");

        var afterReuse = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = second.RefreshToken });
        afterReuse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using var bearer = BearerClient(second.AccessToken);
        (await bearer.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await _factory.WithDbAsync(async db =>
        {
            (await db.UserSessions.AnyAsync(s => s.UserId == 601 && !s.IsRevoked)).Should().BeFalse();
            (await db.RefreshTokens.AnyAsync(t => t.UserId == 601 && !t.IsRevoked)).Should().BeFalse();
        });
    }

    // AUTH-IT-041
    [Fact]
    public async Task GoogleLogin_TokenHopLeEmailMoi_TaoUngVienDaXacThuc()
    {
        var token = FakeGoogleTokenValidator.ValidToken("new.google@example.com", "Google User", "https://lh3.googleusercontent.com/a/x");

        var response = await _client.PostAsJsonAsync("/api/v1/auth/google",
            new GoogleLoginCommand(null, token, "Tên từ client", "https://evil.example.com/a.png"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = (await response.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>())!.Data!;
        result.AccessToken.Should().NotBeNullOrWhiteSpace();
        result.User.Role.Should().Be(TestRoles.Candidate);

        await _factory.WithDbAsync(async db =>
        {
            var user = await db.Users.Include(u => u.Role).AsNoTracking().SingleAsync(u => u.Email == "new.google@example.com");
            user.IsEmailVerified.Should().BeTrue();
            user.Role.Name.Should().Be(TestRoles.Candidate);
            user.FullName.Should().Be("Google User");
            user.AvatarUrl.Should().Be("https://lh3.googleusercontent.com/a/x");
        });
    }

    // AUTH-IT-042
    [Fact]
    public async Task GoogleLogin_TokenClientIdKhac_TraVe401()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/google",
            new GoogleLoginCommand("victim@example.com", FakeGoogleTokenValidator.WrongAudienceToken, null, null));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(response)).Should().Be("GOOGLE_AUTH_FAILED");
        (await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == "victim@example.com"))).Should().BeFalse();
    }

    // AUTH-IT-043
    [Fact]
    public async Task GoogleLogin_TaiKhoanChuaXacThuc_HuyMatKhauVaPhienCu()
    {
        // Kẻ gian đăng ký trước bằng email của nạn nhân (chưa xác thực) và giữ một phiên đăng nhập
        await CreateCandidateWithPasswordAsync(602, "victim2@example.com", emailVerified: false);
        var attackerLogin = await LoginAsync("victim2@example.com");

        // Chủ email thật đăng nhập bằng Google
        var google = await _client.PostAsJsonAsync("/api/v1/auth/google",
            new GoogleLoginCommand(null, FakeGoogleTokenValidator.ValidToken("victim2@example.com"), null, null));
        google.StatusCode.Should().Be(HttpStatusCode.OK);

        // Mật khẩu kẻ gian đặt không còn dùng được
        var passwordLogin = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand("victim2@example.com", Password));
        passwordLogin.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(passwordLogin)).Should().Be("AUTH_INVALID_CREDENTIALS");

        // Phiên cũ của kẻ gian bị thu hồi
        using var attacker = BearerClient(attackerLogin.AccessToken);
        (await attacker.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = attackerLogin.RefreshToken }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == 602))).IsEmailVerified.Should().BeTrue();
    }
}
