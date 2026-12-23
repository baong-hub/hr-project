using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.Login;
using HR.Application.Auth.Commands.RegisterCandidate;
using HR.Application.Auth.Commands.RegisterEmployer;
using HR.Application.Auth.Dtos;
using HR.Application.Common.Models;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HR.IntegrationTests.Authentication.AuthTestSupport;

namespace HR.IntegrationTests.Authentication;

/// <summary>Đăng ký (ứng viên / NTD), đăng nhập, refresh và đăng xuất — các nhánh lỗi và đa thiết bị (AUTH-IT-003…024).</summary>
[Collection(IntegrationTestCollection.Name)]
public class AuthRegisterLoginIntegrationTests : IAsyncLifetime
{
    private readonly HrApiFactory _factory;
    private readonly string _ip = NextIp();
    private readonly HttpClient _client;

    public AuthRegisterLoginIntegrationTests(HrApiFactory factory)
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

    // AUTH-IT-003
    [Fact]
    public async Task DangKyUngVien_EmailTrung_TraVe409()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateUserAsync(db, 801, "dup.case@example.com", TestRoles.Candidate));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/register/candidate",
            new RegisterCandidateCommand("DUP.Case@Example.com", "Password123", "0901234567", "Nguyễn Văn A"));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(response)).Should().Be("AUTH_EMAIL_ALREADY_EXISTS");
        (await _factory.WithDbAsync(db => db.Users.CountAsync(u => u.Email == "dup.case@example.com"))).Should().Be(1);
    }

    // AUTH-IT-004
    [Fact]
    public async Task DangKyUngVien_DuLieuKhongHopLe_TraVe400()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register/candidate",
            new RegisterCandidateCommand("weak@example.com", "abc", "123", "Nguyễn Văn B"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var error = await ErrorAsync(response);
        error!.Code.Should().Be("VALIDATION_FAILED");
        error.Details!.Select(d => d.Field).Should().Contain(["Password", "PhoneNumber"]);
        (await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == "weak@example.com"))).Should().BeFalse();
    }

    // AUTH-IT-005
    [Fact]
    public async Task DangKyNhaTuyenDung_HopLe_TraVe201VaTaoCongTyMoi()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateCompanyAsync(db, 50, "FPT"));

        var response = await _client.PostAsJsonAsync("/api/v1/auth/register/employer",
            new RegisterEmployerCommand("hr.fpt@example.com", "Password123", "Trần Thị C", "0901234567", "Trưởng phòng nhân sự", "FPT"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var data = (await response.Content.ReadFromJsonAsync<ApiResponse<UserDto>>())!.Data!;
        data.Status.Should().Be("PENDING_APPROVAL");
        data.Email.Should().Be("hr.fpt@example.com");

        await _factory.WithDbAsync(async db =>
        {
            var employer = await db.Employers.Include(e => e.Company).Include(e => e.User).AsNoTracking()
                .SingleAsync(e => e.User.Email == "hr.fpt@example.com");
            employer.CompanyId.Should().NotBe(50, "đăng ký NTD không được gắn vào công ty có sẵn trùng tên");
            employer.Company!.Name.Should().Be("FPT");
            employer.Company.VerificationStatus.Should().Be(CompanyVerificationStatus.DRAFT);
            employer.Company.IsVerified.Should().BeFalse();
            employer.RoleInCompany.Should().Be(RoleInCompany.OWNER);
            employer.User.Status.Should().Be(UserStatus.PENDING_APPROVAL);
            (await db.Companies.CountAsync(c => c.Name == "FPT")).Should().Be(2);
        });
    }

    // AUTH-IT-006
    [Fact]
    public async Task DangKyNhaTuyenDung_EmailTrung_TraVe409()
    {
        await _factory.WithDbAsync(db => TestDatabaseHelper.CreateUserAsync(db, 802, "taken.employer@example.com", TestRoles.Candidate));
        var companiesBefore = await _factory.WithDbAsync(db => db.Companies.CountAsync());

        var response = await _client.PostAsJsonAsync("/api/v1/auth/register/employer",
            new RegisterEmployerCommand("taken.employer@example.com", "Password123", "Trần Thị D", "0901234567", "HR", "Công ty D"));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(response)).Should().Be("AUTH_EMAIL_ALREADY_EXISTS");
        (await _factory.WithDbAsync(db => db.Companies.CountAsync())).Should().Be(companiesBefore);
    }

    // AUTH-IT-007
    [Fact]
    public async Task DangKyNhaTuyenDung_ThieuTenCongTy_TraVe400()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/register/employer",
            new RegisterEmployerCommand("nocompany@example.com", "Password123", "Lê Văn E", "0901234567", "HR", ""));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("VALIDATION_FAILED");
        (await ErrorFieldsAsync(response)).Should().Contain("CompanyName");
        (await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == "nocompany@example.com"))).Should().BeFalse();
    }

    // AUTH-IT-013
    [Fact]
    public async Task DangNhap_TaiKhoanBiKhoa_TraVe403()
    {
        await CreateUserWithPasswordAsync(_factory, 803, "blocked@example.com", TestRoles.Candidate);
        await _factory.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == 803);
            user.Status = UserStatus.BLOCKED;
            await db.SaveChangesAsync();
        });

        var response = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand("blocked@example.com", Password));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ErrorCodeAsync(response)).Should().Be("FORBIDDEN"); // middleware gộp AUTH_ACCOUNT_BLOCKED thành FORBIDDEN
        await _factory.WithDbAsync(async db =>
        {
            (await db.UserSessions.CountAsync(s => s.UserId == 803)).Should().Be(0);
            (await db.RefreshTokens.CountAsync(t => t.UserId == 803)).Should().Be(0);
        });
    }

    // AUTH-IT-015
    [Fact]
    public async Task DangNhap_EmailKhongTonTai_TraVe400CungThongDiep()
    {
        await CreateUserWithPasswordAsync(_factory, 804, "exists@example.com", TestRoles.Candidate);

        var wrongPassword = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand("exists@example.com", "WrongPass123"));
        var unknownEmail = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginCommand("nobody@example.com", "WrongPass123"));

        unknownEmail.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        wrongPassword.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var unknownError = await ErrorAsync(unknownEmail);
        var wrongError = await ErrorAsync(wrongPassword);
        unknownError!.Code.Should().Be("AUTH_INVALID_CREDENTIALS");
        wrongError!.Code.Should().Be(unknownError.Code);
        wrongError.Message.Should().Be(unknownError.Message, "không được lộ email có tồn tại hay không");
    }

    // AUTH-IT-017
    [Fact]
    public async Task LamMoiToken_TokenKhongHopLe_TraVe401()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = "khong-ton-tai" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await ErrorCodeAsync(response)).Should().Be("AUTH_INVALID_REFRESH_TOKEN");
    }

    // AUTH-IT-018
    [Fact]
    public async Task LamMoiToken_ThieuToken_TraVe400()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("VALIDATION_FAILED", await response.Content.ReadAsStringAsync());
    }

    // AUTH-IT-022
    [Fact]
    public async Task DangXuat_ChuaDangNhap_TraVe401()
    {
        var response = await _client.PostAsJsonAsync("/api/v1/auth/logout", new { refreshToken = "bat-ky" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // AUTH-IT-023
    [Fact]
    public async Task DangXuat_ThieuRefreshToken_TraVe400()
    {
        await CreateUserWithPasswordAsync(_factory, 805, "logout.empty@example.com", TestRoles.Candidate);
        var login = await LoginAsync(_client, "logout.empty@example.com");
        using var bearer = BearerClient(_factory, login.AccessToken, _ip);

        var response = await bearer.PostAsJsonAsync("/api/v1/auth/logout", new { });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ErrorCodeAsync(response)).Should().Be("VALIDATION_FAILED", await response.Content.ReadAsStringAsync());
        // Phiên vẫn còn hiệu lực
        (await bearer.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // AUTH-IT-024
    [Fact]
    public async Task DangXuat_MotThietBi_ThietBiKhacVanHoatDong()
    {
        await CreateUserWithPasswordAsync(_factory, 806, "two.devices@example.com", TestRoles.Candidate);
        var deviceA = await LoginAsync(_client, "two.devices@example.com");
        var deviceB = await LoginAsync(_client, "two.devices@example.com");
        using var clientA = BearerClient(_factory, deviceA.AccessToken, _ip);
        using var clientB = BearerClient(_factory, deviceB.AccessToken, _ip);

        var logout = await clientA.PostAsJsonAsync("/api/v1/auth/logout", new { refreshToken = deviceA.RefreshToken });

        logout.StatusCode.Should().Be(HttpStatusCode.OK);
        (await clientA.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await clientB.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken = deviceB.RefreshToken }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
