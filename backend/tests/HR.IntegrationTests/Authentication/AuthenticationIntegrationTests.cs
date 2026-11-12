using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.Login;
using HR.Application.Auth.Commands.RegisterCandidate;
using HR.Application.Auth.Dtos;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HR.IntegrationTests.Authentication;

[Collection(IntegrationTestCollection.Name)]
public class AuthenticationIntegrationTests : IAsyncLifetime
{
    private readonly HrApiFactory _factory;
    private readonly HttpClient _client;

    public AuthenticationIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAnonymousClient();
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>Candidate user with a real BCrypt password hash, so /auth/login can verify it.</summary>
    private Task CreateCandidateWithPasswordAsync(int id, string email, string password) => _factory.WithDbAsync(async db =>
    {
        var user = await TestDatabaseHelper.CreateUserAsync(db, id, email, TestRoles.Candidate);
        using var scope = _factory.Services.CreateScope();
        user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(password);
        await db.SaveChangesAsync();
    });

    [Fact]
    public async Task Post_WhenValidCandidateInput_ShouldReturn201Created()
    {
        // Arrange
        var command = new RegisterCandidateCommand(
            Email: "newcandidate_integration@example.com",
            Password: "Password123",
            PhoneNumber: "0901234567",
            FullName: "Integration Candidate"
        );

        // Act
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register/candidate", command);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<UserDto>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeTrue();
        apiResult.Data.Should().NotBeNull();
        apiResult.Data!.Email.Should().Be("newcandidate_integration@example.com");
        apiResult.Data.Role.Should().Be(TestRoles.Candidate);
    }

    [Fact]
    public async Task RegisteredCandidate_ShouldNotBeGrantedAdminRights()
    {
        // Arrange
        var email = "selfregistered@example.com";
        var password = "Password123";
        var register = await _client.PostAsJsonAsync("/api/v1/auth/register/candidate",
            new RegisterCandidateCommand(email, password, "0901234567", "Self Registered"));
        register.StatusCode.Should().Be(HttpStatusCode.Created);

        var accountType = await _factory.WithDbAsync(db => db.Users.Where(u => u.Email == email).Select(u => u.AccountType).SingleAsync());
        accountType.Should().Be(AccountType.User, "CurrentUserService.IsAdmin treats AccountType.Admin users as administrators");

        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand(email, password));
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var token = (await login.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>())!.Data!.AccessToken;

        using var bearerClient = _factory.CreateAnonymousClient();
        bearerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Act: admin-only endpoint ("report:view_all" is granted to no role, only to administrators).
        var response = await bearerClient.GetAsync("/api/v1/reports/admin/summary");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Post_WhenValidLogin_ShouldReturn200WithTokens()
    {
        // Arrange
        var email = "login_success@example.com";
        var password = "Password123";
        await CreateCandidateWithPasswordAsync(500, email, password);

        var command = new LoginCommand(Email: email, Password: password);

        // Act
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", command);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeTrue();
        apiResult.Data.Should().NotBeNull();
        apiResult.Data!.AccessToken.Should().NotBeNullOrEmpty();
        apiResult.Data.RefreshToken.Should().NotBeNullOrEmpty();
        apiResult.Data.User.Role.Should().Be(TestRoles.Candidate);
    }

    [Fact]
    public async Task Login_IssuedAccessToken_ShouldCarrySameIdentityAsTestAuthHandler()
    {
        // Arrange: guards the assumption the test auth handler is built on (same role, level and permissions).
        var email = "login_claims@example.com";
        var password = "Password123";
        await CreateCandidateWithPasswordAsync(501, email, password);
        var expected = await _factory.GetIdentityAsync(501);

        // Act
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand(email, password));

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var login = (await response.Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>())!.Data!;
        login.User.Id.Should().Be(expected.UserId);
        login.User.Role.Should().Be(expected.Roles.Single());
        login.User.Permissions.Should().BeEquivalentTo(expected.Permissions);
        expected.MinRoleLevel.Should().Be(5);

        // The real JWT is accepted by the API (requests without the test header use the real bearer scheme).
        using var bearerClient = _factory.CreateAnonymousClient();
        bearerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        var notifications = await bearerClient.GetAsync("/api/v1/notifications/unread-count");
        notifications.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Logout_ShouldRevokeAccessTokenImmediately_AndRefreshKeepsSession()
    {
        // Arrange
        var email = "logout_revoke@example.com";
        var password = "Password123";
        await CreateCandidateWithPasswordAsync(502, email, password);
        var login = (await (await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand(email, password)))
            .Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>())!.Data!;

        using var bearerClient = _factory.CreateAnonymousClient();
        bearerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        (await bearerClient.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Refresh: token mới vẫn thuộc cùng phiên và dùng được
        var refreshed = (await (await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = login.RefreshToken }))
            .Content.ReadFromJsonAsync<ApiResponse<LoginResultDto>>())!.Data!;
        bearerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", refreshed.AccessToken);
        (await bearerClient.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Act: đăng xuất
        var logout = await bearerClient.PostAsJsonAsync("/api/v1/auth/logout", new { refreshToken = refreshed.RefreshToken });
        logout.StatusCode.Should().Be(HttpStatusCode.OK);

        // Assert: access token còn hạn nhưng bị từ chối ngay; refresh token cũng không dùng lại được
        (await bearerClient.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = refreshed.RefreshToken }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Post_WhenInvalidPassword_ShouldReturn400WithErrorCode()
    {
        // Arrange
        var email = "login_fail@example.com";
        await CreateCandidateWithPasswordAsync(502, email, "CorrectPassword123");

        var command = new LoginCommand(Email: email, Password: "WrongPassword123");

        // Act
        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", command);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeFalse();
        apiResult.Error.Should().NotBeNull();
        apiResult.Error!.Code.Should().Be("AUTH_INVALID_CREDENTIALS");
    }
}
