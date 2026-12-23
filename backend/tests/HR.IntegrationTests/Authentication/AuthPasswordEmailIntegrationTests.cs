using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.GoogleLogin;
using HR.Application.Auth.Commands.Login;
using HR.Application.Auth.Commands.ResetPasswordWithToken;
using HR.Application.Common.Models;
using HR.Application.Common.Security;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HR.IntegrationTests.Authentication.AuthTestSupport;

namespace HR.IntegrationTests.Authentication;

/// <summary>Quên / đặt lại mật khẩu, xác thực email, gửi lại xác thực (nhánh lỗi) và Google thiếu token (AUTH-IT-027…040).</summary>
[Collection(IntegrationTestCollection.Name)]
public class AuthPasswordEmailIntegrationTests : IAsyncLifetime
{
    private const string NewPassword = "NewPassword123";

    private readonly HrApiFactory _factory;
    private readonly string _ip = NextIp();
    private readonly HttpClient _client;

    public AuthPasswordEmailIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
        _client = AnonymousClient(factory, _ip);
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    private Task SeedResetTokenAsync(int userId, string rawToken, DateTime? expiresAtUtc) => _factory.WithDbAsync(async db =>
    {
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.PasswordResetToken = TokenHasher.Hash(rawToken);
        user.PasswordResetTokenExpiresAt = expiresAtUtc;
        await db.SaveChangesAsync();
    });

    private Task SeedVerificationTokenAsync(int userId, string rawToken, DateTime? expiresAtUtc) => _factory.WithDbAsync(async db =>
    {
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.IsEmailVerified = false;
        user.EmailVerificationToken = TokenHasher.Hash(rawToken);
        user.EmailVerificationTokenExpiresAt = expiresAtUtc;
        await db.SaveChangesAsync();
    });

    // AUTH-IT-027
    [Fact]
    public async Task QuenMatKhau_EmailRong_TraVe400()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/forgot-password", new { email = "" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_EMAIL");
    }

    // AUTH-IT-028
    [Fact]
    public async Task DatLaiMatKhau_TokenHopLe_DoiMatKhauVaDaMoiPhien()
    {
        await CreateUserWithPasswordAsync(_factory, 811, "reset.ok@example.com", TestRoles.Candidate);
        var oldSession = await LoginAsync(_client, "reset.ok@example.com");
        await SeedResetTokenAsync(811, "RESET-TOKEN-811", DateTime.UtcNow.AddHours(1));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new ResetPasswordWithTokenCommand("reset.ok@example.com", "RESET-TOKEN-811", NewPassword));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();

        await LoginAsync(_client, "reset.ok@example.com", NewPassword);
        var oldPassword = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand("reset.ok@example.com", Password));
        oldPassword.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var oldBearer = BearerClient(_factory, oldSession.AccessToken, _ip);
        (await oldBearer.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Token dùng một lần
        var reuse = await _client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new ResetPasswordWithTokenCommand("reset.ok@example.com", "RESET-TOKEN-811", "AnotherPass123"));
        reuse.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(reuse)).Should().Be("INVALID_TOKEN");
    }

    // AUTH-IT-029
    [Fact]
    public async Task DatLaiMatKhau_TokenSai_TraVe400()
    {
        await CreateUserWithPasswordAsync(_factory, 812, "reset.wrong@example.com", TestRoles.Candidate);
        await SeedResetTokenAsync(812, "RESET-TOKEN-812", DateTime.UtcNow.AddHours(1));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new ResetPasswordWithTokenCommand("reset.wrong@example.com", "TOKEN-KHAC", NewPassword));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_TOKEN");
        await LoginAsync(_client, "reset.wrong@example.com"); // mật khẩu cũ vẫn dùng được
    }

    // AUTH-IT-030
    [Fact]
    public async Task DatLaiMatKhau_TokenHetHan_TraVe400()
    {
        await CreateUserWithPasswordAsync(_factory, 813, "reset.expired@example.com", TestRoles.Candidate);
        await SeedResetTokenAsync(813, "RESET-TOKEN-813", DateTime.UtcNow.AddMinutes(-1));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new ResetPasswordWithTokenCommand("reset.expired@example.com", "RESET-TOKEN-813", NewPassword));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("TOKEN_EXPIRED");
        await LoginAsync(_client, "reset.expired@example.com");
    }

    // AUTH-IT-031
    [Fact]
    public async Task DatLaiMatKhau_MatKhauYeu_TraVe400()
    {
        await CreateUserWithPasswordAsync(_factory, 814, "reset.weak@example.com", TestRoles.Candidate);
        await SeedResetTokenAsync(814, "RESET-TOKEN-814", DateTime.UtcNow.AddHours(1));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/reset-password",
            new ResetPasswordWithTokenCommand("reset.weak@example.com", "RESET-TOKEN-814", "abc"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("VALIDATION_FAILED");
        (await ErrorFieldsAsync(response)).Should().Contain("NewPassword");
        // Token chưa bị tiêu thụ
        (await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == 814))).PasswordResetToken.Should().NotBeNull();
    }

    // AUTH-IT-033
    [Fact]
    public async Task XacThucEmail_TokenHopLe_TraVe200()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateUserAsync(db, 815, "verify.ok@example.com", TestRoles.Candidate));
        await SeedVerificationTokenAsync(815, "VERIFY-TOKEN-815", DateTime.UtcNow.AddHours(24));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token = "VERIFY-TOKEN-815" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();
        var user = await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == 815));
        user.IsEmailVerified.Should().BeTrue();
        user.EmailVerificationToken.Should().BeNull();
        user.EmailVerificationTokenExpiresAt.Should().BeNull();
    }

    // AUTH-IT-034
    [Fact]
    public async Task XacThucEmail_TokenKhongTonTai_TraVe404()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token = "TOKEN-LA-HOAC" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("USER_NOT_FOUND");
    }

    // AUTH-IT-035
    [Fact]
    public async Task XacThucEmail_TokenRong_TraVe400()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token = "" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_TOKEN");
    }

    // AUTH-IT-036
    [Fact]
    public async Task XacThucEmail_TokenHetHan_TraVe400()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateUserAsync(db, 816, "verify.expired@example.com", TestRoles.Candidate));
        await SeedVerificationTokenAsync(816, "VERIFY-TOKEN-816", DateTime.UtcNow.AddMinutes(-1));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/verify-email", new { token = "VERIFY-TOKEN-816" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("TOKEN_EXPIRED");
        (await _factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == 816))).IsEmailVerified.Should().BeFalse();
    }

    // AUTH-IT-039
    [Fact]
    public async Task GuiLaiXacThuc_EmailRong_TraVe400()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/resend-verification", new { email = "" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("INVALID_EMAIL");
    }

    // AUTH-IT-040
    [Theory]
    [InlineData("/api/v1/auth/google")]
    [InlineData("/api/v1/auth/google-login")]
    public async Task DangNhapGoogle_ThieuToken_TraVe400CaHaiRoute(string route)
    {
        var response = await _client.PostAsJsonAsync(route, new GoogleLoginCommand("someone@example.com", "", null, null));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("GOOGLE_TOKEN_REQUIRED");
        (await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == "someone@example.com"))).Should().BeFalse();
    }
}
