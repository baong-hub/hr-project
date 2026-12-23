using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.Login;
using HR.Application.Common.Models;
using HR.Application.Profile;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HR.IntegrationTests.Authentication.AuthTestSupport;

namespace HR.IntegrationTests.Authentication;

/// <summary>Hồ sơ của tôi và đổi mật khẩu (/api/v1/profile) — AUTH-IT-061…067.</summary>
[Collection(IntegrationTestCollection.Name)]
public class ProfileIntegrationTests : IAsyncLifetime
{
    private const int CandidateId = 850;
    private const string Email = "profile850@example.com";
    private const string NewPassword = "NewPass123!";

    private readonly HrApiFactory _factory;
    private readonly string _ip = NextIp();
    private readonly HttpClient _anonymous;

    public ProfileIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
        _anonymous = AnonymousClient(factory, _ip);
    }

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await CreateUserWithPasswordAsync(_factory, CandidateId, Email, TestRoles.Candidate);
    }

    public Task DisposeAsync()
    {
        _anonymous.Dispose();
        return Task.CompletedTask;
    }

    // AUTH-IT-061
    [Fact]
    public async Task XemHoSo_DaDangNhap_TraVe200()
    {
        using var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.GetAsync("/api/v1/profile");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var profile = (await response.Content.ReadFromJsonAsync<ApiResponse<UserProfileDto>>())!.Data!;
        profile.Id.Should().Be(CandidateId);
        profile.Email.Should().Be(Email);
        profile.PositionNames.Should().Equal(TestRoles.Candidate);
    }

    // AUTH-IT-062
    [Fact]
    public async Task XemHoSo_ChuaDangNhap_TraVe401()
    {
        (await _anonymous.GetAsync("/api/v1/profile")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // AUTH-IT-063
    [Fact]
    public async Task XemHoSo_TaiKhoanVoHieu_TraVe404()
    {
        using var client = await _factory.CreateClientForUserAsync(CandidateId);
        await _factory.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == CandidateId);
            user.IsActive = false;
            await db.SaveChangesAsync();
        });

        var response = await client.GetAsync("/api/v1/profile");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("USER_NOT_FOUND");
    }

    // AUTH-IT-064
    [Fact]
    public async Task DoiMatKhau_HopLe_GiuPhienHienTaiDaPhienKhac()
    {
        var deviceA = await LoginAsync(_anonymous, Email);
        var deviceB = await LoginAsync(_anonymous, Email);
        using var clientA = BearerClient(_factory, deviceA.AccessToken, _ip);
        using var clientB = BearerClient(_factory, deviceB.AccessToken, _ip);

        var response = await clientA.PutAsJsonAsync("/api/v1/profile/change-password",
            new ChangePasswordRequestDto(Password, NewPassword, NewPassword));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await clientA.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await clientB.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        await LoginAsync(_anonymous, Email, NewPassword);
        (await _anonymous.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand(Email, Password)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // AUTH-IT-065
    [Fact]
    public async Task DoiMatKhau_SaiMatKhauCu_TraVe400()
    {
        using var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.PutAsJsonAsync("/api/v1/profile/change-password",
            new ChangePasswordRequestDto("WrongOld123!", NewPassword, NewPassword));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await ErrorAsync(response);
        error!.Code.Should().Be("VALIDATION_FAILED");
        error.Details![0].Field.Should().Be("OldPassword");
        await LoginAsync(_anonymous, Email); // mật khẩu không đổi
    }

    // AUTH-IT-066
    [Theory]
    [InlineData("NewPass1234", "NewPass1234", "NewPassword")]      // thiếu ký tự đặc biệt
    [InlineData("NewPass123!", "NewPass123?", "ConfirmPassword")] // nhập lại không khớp
    public async Task DoiMatKhau_MatKhauMoiKhongHopLe_TraVe400(string newPassword, string confirmPassword, string field)
    {
        using var client = await _factory.CreateClientForUserAsync(CandidateId);

        var response = await client.PutAsJsonAsync("/api/v1/profile/change-password",
            new ChangePasswordRequestDto(Password, newPassword, confirmPassword));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("VALIDATION_FAILED");
        (await ErrorFieldsAsync(response)).Should().Contain(field);
    }

    // AUTH-IT-067
    [Fact]
    public async Task DoiMatKhau_ChuaDangNhap_TraVe401()
    {
        var response = await _anonymous.PutAsJsonAsync("/api/v1/profile/change-password",
            new ChangePasswordRequestDto(Password, NewPassword, NewPassword));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
