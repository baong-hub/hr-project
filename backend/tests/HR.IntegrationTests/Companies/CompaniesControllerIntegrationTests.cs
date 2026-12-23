using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Companies.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using HR.Application.Companies.Team;
using HR.IntegrationTests.Authentication;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using HR.Application.Common.Interfaces;
using static HR.IntegrationTests.Authentication.AuthTestSupport;
using Xunit;

namespace HR.IntegrationTests.Companies;

[Collection(IntegrationTestCollection.Name)]
public class CompaniesControllerIntegrationTests : IAsyncLifetime
{
    private readonly HrApiFactory _factory;

    public CompaniesControllerIntegrationTests(HrApiFactory factory)
    {
        _factory = factory;
    }

    public Task InitializeAsync() => _factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static Company NewCompany(int id, string name, string address, string industry, string sizeRange) => new()
    {
        Id = id,
        Code = $"C{id}",
        Name = name,
        Address = address,
        Industry = industry,
        SizeRange = sizeRange,
        IsVerified = true,
        VerificationStatus = CompanyVerificationStatus.VERIFIED,
    };

    [Fact]
    public async Task Get_WhenSearchByName_ShouldReturn200OkWithMatchingCompanies()
    {
        // Arrange
        await _factory.WithDbAsync(async db =>
        {
            db.Companies.AddRange(
                NewCompany(10, "FPT Software", "Hà Nội", "Công nghệ thông tin", "1000+"),
                NewCompany(20, "Viettel Group", "Hà Nội", "Công nghệ thông tin", "1000+"));
            await db.SaveChangesAsync();
        });

        // Act
        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/companies?search=FPT");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var apiResult = await response.Content.ReadFromJsonAsync<ApiResponse<PagedResult<CompanyDto>>>();
        apiResult.Should().NotBeNull();
        apiResult!.Success.Should().BeTrue();
        apiResult.Data.Should().NotBeNull();
        apiResult.Data!.Items.Should().ContainSingle();
        apiResult.Data.Items[0].Name.Should().Be("FPT Software");
    }

    [Fact]
    public async Task PostFollow_WhenAnonymousUser_ShouldReturn401Unauthorized()
    {
        // Arrange
        await _factory.WithDbAsync(async db =>
        {
            db.Companies.Add(NewCompany(30, "Mock Corp", "HCM", "Education", "10-50"));
            await db.SaveChangesAsync();
        });

        // Act
        var response = await _factory.CreateAnonymousClient().PostAsync("/api/v1/companies/30/follow", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var follows = await _factory.WithDbAsync(db => db.CandidateFollows.CountAsync());
        follows.Should().Be(0);
    }

    [Fact]
    public async Task PostFollow_WhenEmployer_ShouldReturn403Forbidden()
    {
        // Arrange: employers do not hold "job:save" (saved-jobs:view), so they cannot follow companies.
        await _factory.WithDbAsync(async db =>
        {
            db.Companies.Add(NewCompany(30, "Mock Corp", "HCM", "Education", "10-50"));
            await db.SaveChangesAsync();
            await TestDatabaseHelper.CreateEmployerAsync(db, userId: 60, employerId: 60, companyId: 30);
        });
        var client = await _factory.CreateClientForUserAsync(60);

        // Act
        var response = await client.PostAsync("/api/v1/companies/30/follow", null);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PostFollow_WhenAuthenticatedCandidate_ShouldToggleFollowAndReturn200Ok()
    {
        // Arrange
        const int candidateId = 50;
        await _factory.WithDbAsync(async db =>
        {
            db.Companies.Add(NewCompany(40, "Follow Target Corp", "HCM", "Marketing", "50-100"));
            await db.SaveChangesAsync();
            await TestDatabaseHelper.CreateCandidateAsync(db, candidateId);
        });
        var client = await _factory.CreateClientForUserAsync(candidateId);

        // Act - Call 1 (Follow)
        var response1 = await client.PostAsync("/api/v1/companies/40/follow", null);

        // Assert 1
        response1.StatusCode.Should().Be(HttpStatusCode.OK);
        var result1 = await response1.Content.ReadFromJsonAsync<ApiResponse<FollowResultDto>>();
        result1.Should().NotBeNull();
        result1!.Success.Should().BeTrue();
        result1.Data!.IsFollowing.Should().BeTrue();
        result1.Data.FollowersCount.Should().Be(1);

        var hasFollow = await _factory.WithDbAsync(db => db.CandidateFollows.AnyAsync(cf => cf.CandidateId == candidateId && cf.CompanyId == 40));
        hasFollow.Should().BeTrue();

        // Act - Call 2 (Toggle Unfollow)
        var response2 = await client.PostAsync("/api/v1/companies/40/follow", null);

        // Assert 2
        response2.StatusCode.Should().Be(HttpStatusCode.OK);
        var result2 = await response2.Content.ReadFromJsonAsync<ApiResponse<FollowResultDto>>();
        result2.Should().NotBeNull();
        result2!.Success.Should().BeTrue();
        result2.Data!.IsFollowing.Should().BeFalse();
        result2.Data.FollowersCount.Should().Be(0);

        hasFollow = await _factory.WithDbAsync(db => db.CandidateFollows.AnyAsync(cf => cf.CandidateId == candidateId && cf.CompanyId == 40));
        hasFollow.Should().BeFalse();
    }

    // COMP-IT-025 [BUG-COMP-02]
    [Fact]
    public async Task Verify_AdminGuiActionKhongHopLe_TraVe400()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, 1, "admin@example.com", TestRoles.SuperAdmin);
            var company = await TestDatabaseHelper.CreateCompanyAsync(db, 50, "Công ty chờ duyệt", verified: false);
            company.VerificationStatus = CompanyVerificationStatus.PENDING_VERIFICATION;
            await db.SaveChangesAsync();
        });
        var admin = await _factory.CreateClientForUserAsync(1);

        var response = await admin.PostAsJsonAsync("/api/v1/companies/50/verify", new { action = "FOO" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ApiResponse<object>>())!.Error!.Code.Should().Be("COMPANY_VERIFY_INVALID_ACTION");
        await _factory.WithDbAsync(async db =>
        {
            var company = await db.Companies.AsNoTracking().SingleAsync(c => c.Id == 50);
            company.VerificationStatus.Should().Be(CompanyVerificationStatus.PENDING_VERIFICATION);
            company.IsVerified.Should().BeFalse();
        });
    }

    // ===================== Hỗ trợ =====================

    private const int AdminId = 1;
    private const int OwnerId = 300;      // OWNER công ty 30
    private const int HrManagerId = 301;  // HR_MANAGER công ty 30
    private const int RecruiterId = 302;  // RECRUITER công ty 30
    private const int OtherOwnerId = 310; // OWNER công ty 31
    private const int CandidateId = 400;

    /// <summary>ResponseCaching của GET /companies không phân biệt header X-Test-User: luôn bỏ qua cache.</summary>
    private static async Task<HttpResponseMessage> GetNoCacheAsync(HttpClient client, string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return await client.SendAsync(request);
    }

    private static async Task<T> DataAsync<T>(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApiResponse<T>>())!.Data!;
    }

    private static async Task ShouldFailAsync(HttpResponseMessage response, HttpStatusCode status, string code, string? message = null)
    {
        response.StatusCode.Should().Be(status, await response.Content.ReadAsStringAsync());
        var error = await ErrorAsync(response);
        error!.Code.Should().Be(code);
        if (message != null) error.Message.Should().Be(message);
    }

    private Task SeedAdminAsync() => _factory.WithDbAsync(db => TestDatabaseHelper.CreateUserAsync(db, AdminId, "admin@example.com", TestRoles.SuperAdmin));

    private Task SeedCandidateAsync() => _factory.WithDbAsync(db => TestDatabaseHelper.CreateCandidateAsync(db, CandidateId));

    /// <summary>Công ty 30 (OWNER 300, RECRUITER 302, tuỳ chọn HR_MANAGER 301) và công ty 31 (OWNER 310).</summary>
    private Task SeedTeamsAsync(bool withHrManager = false) => _factory.WithDbAsync(async db =>
    {
        db.Companies.AddRange(
            NewCompany(30, "ACME", "Hà Nội", "Công nghệ thông tin", "50-100"),
            NewCompany(31, "BETA", "Đà Nẵng", "Bất động sản", "10-50"));
        await db.SaveChangesAsync();
        await AddEmployerAsync(db, OwnerId, 30, RoleInCompany.OWNER);
        await AddEmployerAsync(db, RecruiterId, 30, RoleInCompany.RECRUITER);
        await AddEmployerAsync(db, OtherOwnerId, 31, RoleInCompany.OWNER);
        if (withHrManager) await AddEmployerAsync(db, HrManagerId, 30, RoleInCompany.HR_MANAGER);
    });

    private static async Task AddEmployerAsync(HR.Infrastructure.Persistence.ApplicationDbContext db, int userId, int companyId, RoleInCompany role)
    {
        var employer = await TestDatabaseHelper.CreateEmployerAsync(db, userId, userId, companyId);
        employer.RoleInCompany = role;
        await db.SaveChangesAsync();
    }

    private Task AddSubscriptionAsync(int companyId, SubscriptionPlan plan) => _factory.WithDbAsync(async db =>
    {
        db.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = companyId, PlanName = plan, StartDate = DateTime.Today.AddDays(-1), EndDate = DateTime.Today.AddDays(30)
        });
        await db.SaveChangesAsync();
    });

    private static object UpdateBody(int id, string name = "ACME Mới", string? website = "https://acme.vn") => new
    {
        id, name, logoUrl = (string?)null, bannerUrl = (string?)null, description = "Mô tả mới", website,
        sizeRange = "100-500", industry = "Công nghệ thông tin", addressList = "Quận 1, TP. Hồ Chí Minh"
    };

    // ===================== GET /companies =====================

    // COMP-IT-002
    [Fact]
    public async Task Get_CongTyBiTuChoiHoacDinhChi_KhongNamTrongDanhSach()
    {
        await _factory.WithDbAsync(async db =>
        {
            var rejected = NewCompany(11, "Rejected Co", "HN", "IT", "10-50");
            rejected.VerificationStatus = CompanyVerificationStatus.REJECTED;
            rejected.IsVerified = false;
            var suspended = NewCompany(12, "Suspended Co", "HN", "IT", "10-50");
            suspended.VerificationStatus = CompanyVerificationStatus.SUSPENDED;
            suspended.IsVerified = false;
            db.Companies.AddRange(NewCompany(10, "Verified Co", "HN", "IT", "10-50"), rejected, suspended);
            await db.SaveChangesAsync();
        });

        var data = await DataAsync<PagedResult<CompanyDto>>(await GetNoCacheAsync(_factory.CreateAnonymousClient(), "/api/v1/companies?pageSize=50"));

        var ids = data.Items.Select(c => c.Id).ToList();
        ids.Should().Contain(10).And.NotContain(11).And.NotContain(12);
    }

    // COMP-IT-003
    [Fact]
    public async Task Get_LocNganhVaTinh_TraDungCongTyVaTongSo()
    {
        await _factory.WithDbAsync(async db =>
        {
            db.Companies.AddRange(
                NewCompany(10, "IT HCM", "Quận 1, TP. Hồ Chí Minh", "Công nghệ thông tin", "10-50"),
                NewCompany(11, "IT Hà Nội", "Cầu Giấy, Hà Nội", "Công nghệ thông tin", "10-50"),
                NewCompany(12, "Ngân hàng HCM", "Quận 3, TP. Hồ Chí Minh", "Ngân hàng", "10-50"));
            await db.SaveChangesAsync();
        });

        var data = await DataAsync<PagedResult<CompanyDto>>(await GetNoCacheAsync(_factory.CreateAnonymousClient(),
            "/api/v1/companies?industry=cong-nghe-thong-tin&province=ho-chi-minh"));

        data.Items.Select(c => c.Id).Should().Equal(10);
        data.Meta.Total.Should().Be(1);
    }

    // COMP-IT-004
    [Fact]
    public async Task Get_PageSizeVuotGioiHan_KepVe100()
    {
        var data = await DataAsync<PagedResult<CompanyDto>>(await GetNoCacheAsync(_factory.CreateAnonymousClient(), "/api/v1/companies?page=0&pageSize=1000"));

        data.Meta.Page.Should().Be(1);
        data.Meta.PageSize.Should().Be(100);
    }

    // COMP-IT-005
    [Fact]
    public async Task Get_UngVienDaDangNhap_TraIsFollowingTheoNguoiGoi()
    {
        await _factory.WithDbAsync(async db =>
        {
            db.Companies.AddRange(NewCompany(10, "Company A", "HN", "IT", "10-50"), NewCompany(11, "Company B", "HN", "IT", "10-50"));
            await db.SaveChangesAsync();
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateId);
            db.CandidateFollows.Add(new CandidateFollow { CandidateId = CandidateId, CompanyId = 10, FollowedAt = DateTime.Now });
            await db.SaveChangesAsync();
        });
        const string url = "/api/v1/companies?search=Company";

        var mine = await DataAsync<PagedResult<CompanyDto>>(await GetNoCacheAsync(await _factory.CreateClientForUserAsync(CandidateId), url));
        mine.Items.Single(c => c.Id == 10).IsFollowing.Should().BeTrue();
        mine.Items.Single(c => c.Id == 11).IsFollowing.Should().BeFalse();

        var guest = await DataAsync<PagedResult<CompanyDto>>(await GetNoCacheAsync(_factory.CreateAnonymousClient(), url));
        guest.Items.Should().OnlyContain(c => c.IsFollowing == null);
    }

    // ===================== GET /companies/{id} =====================

    // COMP-IT-006
    [Fact]
    public async Task GetById_CongTyTonTai_Tra200()
    {
        await _factory.WithDbAsync(async db => { db.Companies.Add(NewCompany(10, "Chi tiết Co", "HN", "IT", "10-50")); await db.SaveChangesAsync(); });

        var dto = await DataAsync<CompanyDto>(await GetNoCacheAsync(_factory.CreateAnonymousClient(), "/api/v1/companies/10"));

        dto.Id.Should().Be(10);
        dto.Name.Should().Be("Chi tiết Co");
        dto.IsFollowing.Should().BeNull();
    }

    // COMP-IT-007
    [Fact]
    public async Task GetById_KhongTonTai_Tra404()
    {
        await ShouldFailAsync(await GetNoCacheAsync(_factory.CreateAnonymousClient(), "/api/v1/companies/99999"), HttpStatusCode.NotFound, "COMPANY_NOT_FOUND");
    }

    // COMP-IT-008
    [Fact]
    public async Task GetById_CongTyDaXoaMem_Tra404()
    {
        await _factory.WithDbAsync(async db =>
        {
            var company = NewCompany(10, "Đã xoá", "HN", "IT", "10-50");
            company.DeletedAt = DateTime.Now;
            db.Companies.Add(company);
            await db.SaveChangesAsync();
        });

        await ShouldFailAsync(await GetNoCacheAsync(_factory.CreateAnonymousClient(), "/api/v1/companies/10"), HttpStatusCode.NotFound, "COMPANY_NOT_FOUND");
    }

    // ===================== PUT /companies/{id} =====================

    // COMP-IT-009
    [Fact]
    public async Task Put_NtdCapNhatCongTyMinh_Tra200VaLuuDb()
    {
        await SeedTeamsAsync();
        var client = await _factory.CreateClientForUserAsync(OwnerId);

        var dto = await DataAsync<CompanyDto>(await client.PutAsJsonAsync("/api/v1/companies/30", UpdateBody(30)));

        dto.Name.Should().Be("ACME Mới");
        var saved = await _factory.WithDbAsync(db => db.Companies.AsNoTracking().SingleAsync(c => c.Id == 30));
        saved.Name.Should().Be("ACME Mới");
        saved.Address.Should().Be("Quận 1, TP. Hồ Chí Minh");
    }

    // COMP-IT-010
    [Fact]
    public async Task Put_ChuaDangNhap_Tra401()
    {
        await SeedTeamsAsync();

        var response = await _factory.CreateAnonymousClient().PutAsJsonAsync("/api/v1/companies/30", UpdateBody(30));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // COMP-IT-011
    [Fact]
    public async Task Put_UngVien_Tra403()
    {
        await SeedTeamsAsync();
        await SeedCandidateAsync();

        var response = await (await _factory.CreateClientForUserAsync(CandidateId)).PutAsJsonAsync("/api/v1/companies/30", UpdateBody(30));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // COMP-IT-012 (middleware gộp mã 403 thành FORBIDDEN; nhận diện COMPANY_FORBIDDEN_UPDATE qua thông điệp)
    [Fact]
    public async Task Put_NtdCongTyKhac_Tra403()
    {
        await SeedTeamsAsync();

        var response = await (await _factory.CreateClientForUserAsync(OtherOwnerId)).PutAsJsonAsync("/api/v1/companies/30", UpdateBody(30));

        await ShouldFailAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN", "Bạn không có quyền cập nhật thông tin doanh nghiệp này.");
        (await _factory.WithDbAsync(db => db.Companies.AsNoTracking().SingleAsync(c => c.Id == 30))).Name.Should().Be("ACME");
    }

    // COMP-IT-013
    [Fact]
    public async Task Put_IdKhongKhop_Tra400()
    {
        await SeedTeamsAsync();

        var response = await (await _factory.CreateClientForUserAsync(OwnerId)).PutAsJsonAsync("/api/v1/companies/30", UpdateBody(31));

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        (await ErrorFieldsAsync(response)).Should().Contain("id");
    }

    // COMP-IT-014
    [Fact]
    public async Task Put_DuLieuKhongHopLe_Tra400()
    {
        await SeedTeamsAsync();

        var response = await (await _factory.CreateClientForUserAsync(OwnerId))
            .PutAsJsonAsync("/api/v1/companies/30", UpdateBody(30, name: "", website: "abc"));

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        var fields = await ErrorFieldsAsync(response);
        fields.Should().Contain(f => f.Equals("Name", StringComparison.OrdinalIgnoreCase));
        fields.Should().Contain(f => f.Equals("Website", StringComparison.OrdinalIgnoreCase));
    }

    // COMP-IT-015
    [Fact]
    public async Task Put_KhongTonTai_Tra404()
    {
        await SeedAdminAsync();

        var response = await (await _factory.CreateClientForUserAsync(AdminId)).PutAsJsonAsync("/api/v1/companies/99999", UpdateBody(99999));

        await ShouldFailAsync(response, HttpStatusCode.NotFound, "COMPANY_NOT_FOUND");
    }

    // ===================== POST /companies/{id}/follow =====================

    // COMP-IT-019
    [Fact]
    public async Task PostFollow_CongTyKhongTonTai_Tra404()
    {
        await SeedCandidateAsync();

        var response = await (await _factory.CreateClientForUserAsync(CandidateId)).PostAsync("/api/v1/companies/99999/follow", null);

        await ShouldFailAsync(response, HttpStatusCode.NotFound, "COMPANY_NOT_FOUND");
    }

    // ===================== POST /companies/{id}/verify =====================

    // COMP-IT-020
    [Fact]
    public async Task PostVerify_NtdGuiYeuCau_Tra200ChoDuyet()
    {
        await SeedTeamsAsync();

        var dto = await DataAsync<CompanyDto>(await (await _factory.CreateClientForUserAsync(OwnerId))
            .PostAsJsonAsync("/api/v1/companies/30/verify", new { action = "REQUEST", taxCode = "0101234567" }));

        dto.VerificationStatus.Should().Be("PENDING_VERIFICATION");
        var saved = await _factory.WithDbAsync(db => db.Companies.AsNoTracking().SingleAsync(c => c.Id == 30));
        saved.TaxCode.Should().Be("0101234567");
        saved.VerificationStatus.Should().Be(CompanyVerificationStatus.PENDING_VERIFICATION);
    }

    // COMP-IT-021
    [Fact]
    public async Task PostVerify_AdminDuyet_Tra200DaXacMinh()
    {
        await SeedAdminAsync();
        await _factory.WithDbAsync(async db =>
        {
            var company = await TestDatabaseHelper.CreateCompanyAsync(db, 50, "Chờ duyệt", verified: false);
            company.VerificationStatus = CompanyVerificationStatus.PENDING_VERIFICATION;
            await db.SaveChangesAsync();
        });

        var dto = await DataAsync<CompanyDto>(await (await _factory.CreateClientForUserAsync(AdminId))
            .PostAsJsonAsync("/api/v1/companies/50/verify", new { action = "APPROVE" }));

        dto.IsVerified.Should().BeTrue();
        (await _factory.WithDbAsync(db => db.Companies.AsNoTracking().SingleAsync(c => c.Id == 50)))
            .VerificationStatus.Should().Be(CompanyVerificationStatus.VERIFIED);
    }

    // COMP-IT-022 (mã FORBIDDEN chung; nhận diện COMPANY_VERIFY_FORBIDDEN qua thông điệp)
    [Fact]
    public async Task PostVerify_NtdTuDuyet_Tra403()
    {
        await SeedTeamsAsync();

        var response = await (await _factory.CreateClientForUserAsync(OwnerId)).PostAsJsonAsync("/api/v1/companies/30/verify", new { action = "APPROVE" });

        await ShouldFailAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN", "Bạn không có quyền thực hiện thao tác xác minh này.");
    }

    // COMP-IT-023
    [Fact]
    public async Task PostVerify_ChuaDangNhap_Tra401()
    {
        await SeedTeamsAsync();

        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/companies/30/verify", new { action = "REQUEST" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // COMP-IT-024
    [Fact]
    public async Task PostVerify_UngVien_Tra403()
    {
        await SeedTeamsAsync();
        await SeedCandidateAsync();

        var response = await (await _factory.CreateClientForUserAsync(CandidateId)).PostAsJsonAsync("/api/v1/companies/30/verify", new { action = "REQUEST" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    // COMP-IT-026
    [Fact]
    public async Task PostVerify_KhongTonTai_Tra404()
    {
        await SeedAdminAsync();

        var response = await (await _factory.CreateClientForUserAsync(AdminId)).PostAsJsonAsync("/api/v1/companies/99999/verify", new { action = "APPROVE" });

        await ShouldFailAsync(response, HttpStatusCode.NotFound, "COMPANY_NOT_FOUND");
    }

    // ===================== GET /companies/my/team =====================

    // COMP-IT-027
    [Fact]
    public async Task GetMyTeam_Owner_Tra200DanhSach()
    {
        await SeedTeamsAsync();
        await AddSubscriptionAsync(30, SubscriptionPlan.PRO);

        var team = await DataAsync<RecruiterTeamDto>(await (await _factory.CreateClientForUserAsync(OwnerId)).GetAsync("/api/v1/companies/my/team"));

        team.Members.Select(m => m.EmployerId).Should().Equal(OwnerId, RecruiterId);
        team.Members[0].RoleInCompany.Should().Be("OWNER");
        team.CanManage.Should().BeTrue();
        team.MaxRecruiters.Should().Be(HR.Domain.Rules.SubscriptionPlanCatalog.Get(SubscriptionPlan.PRO).MaxRecruiters);
    }

    // COMP-IT-028
    [Fact]
    public async Task GetMyTeam_ChuaDangNhap_Tra401()
    {
        (await _factory.CreateAnonymousClient().GetAsync("/api/v1/companies/my/team")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // COMP-IT-029 (mã FORBIDDEN chung; nhận diện COMPANY_REQUIRED qua thông điệp)
    [Fact]
    public async Task GetMyTeam_AdminKhongThuocCongTy_Tra403()
    {
        await SeedAdminAsync();

        var response = await (await _factory.CreateClientForUserAsync(AdminId)).GetAsync("/api/v1/companies/my/team");

        await ShouldFailAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN", "Tài khoản chưa được liên kết với doanh nghiệp.");
    }

    // ===================== POST /companies/my/team =====================

    // COMP-IT-030
    [Fact]
    public async Task PostTeam_OwnerThemHopLe_Tra200VaTaoTaiKhoan()
    {
        var emails = new RecordingEmailService();
        await using var host = _factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailService>();
            services.AddSingleton(emails.CreateProxy());
        }));
        host.CreateClient().Dispose(); // khởi động host con (chạy migrate + DataSeeder) rồi mới seed
        await _factory.ResetDatabaseAsync();
        await SeedTeamsAsync();
        await AddSubscriptionAsync(30, SubscriptionPlan.PRO);
        var client = host.CreateClient();
        (await _factory.GetIdentityAsync(OwnerId)).ApplyTo(client.DefaultRequestHeaders);

        var member = await DataAsync<RecruiterMemberDto>(await client.PostAsJsonAsync("/api/v1/companies/my/team",
            new { fullName = "Thành viên Mới", email = "  New.Member@Example.com ", position = "HR" }));

        member.Email.Should().Be("new.member@example.com");
        member.RoleInCompany.Should().Be("RECRUITER");
        await _factory.WithDbAsync(async db =>
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == "new.member@example.com");
            (await db.Employers.AsNoTracking().SingleAsync(e => e.UserId == user.Id)).Should()
                .BeEquivalentTo(new { CompanyId = (int?)30, RoleInCompany = RoleInCompany.RECRUITER });
            (await db.UserRoles.CountAsync(ur => ur.UserId == user.Id)).Should().Be(1);
            (await db.UserPermissions.CountAsync(up => up.UserId == user.Id)).Should().BeGreaterThan(0);
        });

        // Email gửi nền (không await): chờ tối đa 5 giây
        for (var i = 0; i < 50 && emails.Sent.Length == 0; i++) await Task.Delay(100);
        emails.Sent.Should().ContainSingle().Which.To.Should().Be("new.member@example.com");
    }

    // COMP-IT-031 (mã FORBIDDEN chung; nhận diện TEAM_MANAGE_FORBIDDEN qua thông điệp)
    [Fact]
    public async Task PostTeam_Recruiter_Tra403()
    {
        await SeedTeamsAsync();
        await AddSubscriptionAsync(30, SubscriptionPlan.PRO);

        var response = await (await _factory.CreateClientForUserAsync(RecruiterId))
            .PostAsJsonAsync("/api/v1/companies/my/team", new { fullName = "X", email = "x@example.com" });

        await ShouldFailAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN", "Chỉ chủ doanh nghiệp hoặc trưởng nhân sự mới được thêm thành viên tuyển dụng.");
    }

    // COMP-IT-032 (mã FORBIDDEN chung; nhận diện PLAN_RECRUITER_LIMIT_REACHED qua thông điệp)
    [Fact]
    public async Task PostTeam_VuotHanMuc_Tra403()
    {
        await SeedTeamsAsync(); // không có gói -> FREE (1 tài khoản), công ty đã có 2 thành viên

        var response = await (await _factory.CreateClientForUserAsync(OwnerId))
            .PostAsJsonAsync("/api/v1/companies/my/team", new { fullName = "X", email = "x@example.com" });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var error = await ErrorAsync(response);
        error!.Code.Should().Be("FORBIDDEN");
        error.Message.Should().StartWith("Gói FREE cho phép tối đa 1 tài khoản tuyển dụng");
        (await _factory.WithDbAsync(db => db.Users.AnyAsync(u => u.Email == "x@example.com"))).Should().BeFalse();
    }

    // COMP-IT-033
    [Fact]
    public async Task PostTeam_EmailTrung_Tra409()
    {
        await SeedTeamsAsync();
        await AddSubscriptionAsync(30, SubscriptionPlan.PRO);

        var response = await (await _factory.CreateClientForUserAsync(OwnerId))
            .PostAsJsonAsync("/api/v1/companies/my/team", new { fullName = "Trùng", email = $"employer{OtherOwnerId}@example.com" });

        await ShouldFailAsync(response, HttpStatusCode.Conflict, "AUTH_EMAIL_ALREADY_EXISTS");
    }

    // COMP-IT-034
    [Fact]
    public async Task PostTeam_EmailKhongHopLe_Tra400()
    {
        await SeedTeamsAsync();
        await AddSubscriptionAsync(30, SubscriptionPlan.PRO);

        var response = await (await _factory.CreateClientForUserAsync(OwnerId))
            .PostAsJsonAsync("/api/v1/companies/my/team", new { fullName = "Sai email", email = "abc" });

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
    }

    // COMP-IT-035
    [Fact]
    public async Task PostTeam_ChuaDangNhap_Tra401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/companies/my/team", new { fullName = "X", email = "x@example.com" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ===================== DELETE /companies/my/team/{employerId} =====================

    // COMP-IT-036
    [Fact]
    public async Task DeleteTeam_OwnerXoaRecruiter_Tra200VaThuHoiPhien()
    {
        await SeedTeamsAsync();
        // RECRUITER có mật khẩu thật để đăng nhập lấy phiên (JWT + session)
        await _factory.WithDbAsync(async db =>
        {
            using var scope = _factory.Services.CreateScope();
            var user = await db.Users.SingleAsync(u => u.Id == RecruiterId);
            user.PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(Password);
            user.IsEmailVerified = true;
            await db.SaveChangesAsync();
        });
        var login = await LoginAsync(AnonymousClient(_factory), $"employer{RecruiterId}@example.com");
        var recruiterSession = BearerClient(_factory, login.AccessToken);
        (await recruiterSession.GetAsync("/api/v1/companies/my/team")).StatusCode.Should().Be(HttpStatusCode.OK);

        var removed = await DataAsync<bool>(await (await _factory.CreateClientForUserAsync(OwnerId)).DeleteAsync($"/api/v1/companies/my/team/{RecruiterId}"));

        removed.Should().BeTrue();
        await _factory.WithDbAsync(async db =>
        {
            (await db.Employers.IgnoreQueryFilters().AsNoTracking().SingleAsync(e => e.Id == RecruiterId)).DeletedAt.Should().NotBeNull();
            (await db.Users.AsNoTracking().SingleAsync(u => u.Id == RecruiterId)).IsActive.Should().BeFalse();
        });
        (await recruiterSession.GetAsync("/api/v1/companies/my/team")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // COMP-IT-037
    [Fact]
    public async Task DeleteTeam_XoaChu_Tra400()
    {
        await SeedTeamsAsync(withHrManager: true);

        var response = await (await _factory.CreateClientForUserAsync(HrManagerId)).DeleteAsync($"/api/v1/companies/my/team/{OwnerId}");

        await ShouldFailAsync(response, HttpStatusCode.BadRequest, "TEAM_CANNOT_REMOVE");
    }

    // COMP-IT-038
    [Fact]
    public async Task DeleteTeam_CongTyKhac_Tra404()
    {
        await SeedTeamsAsync();

        var response = await (await _factory.CreateClientForUserAsync(OwnerId)).DeleteAsync($"/api/v1/companies/my/team/{OtherOwnerId}");

        await ShouldFailAsync(response, HttpStatusCode.NotFound, "EMPLOYER_NOT_FOUND");
        (await _factory.WithDbAsync(db => db.Employers.AnyAsync(e => e.Id == OtherOwnerId))).Should().BeTrue();
    }

    // COMP-IT-039 (mã FORBIDDEN chung; nhận diện TEAM_MANAGE_FORBIDDEN qua thông điệp)
    [Fact]
    public async Task DeleteTeam_Recruiter_Tra403()
    {
        await SeedTeamsAsync(withHrManager: true);

        var response = await (await _factory.CreateClientForUserAsync(RecruiterId)).DeleteAsync($"/api/v1/companies/my/team/{HrManagerId}");

        await ShouldFailAsync(response, HttpStatusCode.Forbidden, "FORBIDDEN", "Chỉ chủ doanh nghiệp hoặc trưởng nhân sự mới được xóa thành viên tuyển dụng.");
    }
}
