using Microsoft.Extensions.Configuration;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Auth.Commands.GoogleLogin;
using HR.Application.Auth.Commands.RegisterCandidate;
using HR.Application.Auth.Commands.RegisterEmployer;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Authentication;

/// <summary>Đăng ký ứng viên / nhà tuyển dụng và các nhánh đăng nhập Google không cần gọi mạng.</summary>
public class RegisterAndGoogleCoverageTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly IBackgroundEmailQueue _emailQueue = Substitute.For<IBackgroundEmailQueue>();
    private readonly Microsoft.Extensions.Configuration.IConfiguration _config =
        new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new System.Collections.Generic.Dictionary<string, string?> { ["Frontend:BaseUrl"] = "https://hr.test" })
            .Build();
    private readonly IPasswordHasher _passwordHasher = Substitute.For<IPasswordHasher>();

    public RegisterAndGoogleCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _passwordHasher.Hash(Arg.Any<string>()).Returns(ci => "HASH:" + ci.Arg<string>());
        _context.Permissions.AddRange(
            new Permission { Id = 1, Code = "jobs:view", Name = "a", MenuId = 1 },
            new Permission { Id = 2, Code = "jobs:create", Name = "b", MenuId = 1 });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void SeedExistingUser(string email) =>
        _context.Users.Add(new User { Id = 100, Username = email, Email = email, PasswordHash = "x", PhoneNumber = "0" });

    // ================= RegisterCandidate =================

    private static RegisterCandidateCommand CandidateCmd(string email = "  NewCandidate@Example.com ") =>
        new(email, "Strong123", " 0912345678 ", "  Trần Thị B  ");

    [Fact]
    public async Task DangKyUngVien_EmailDaTonTaiKhacHoaThuong_NemConflict()
    {
        SeedExistingUser("newcandidate@example.com");
        _context.Roles.Add(new Role { Id = 1, Name = "CANDIDATE", RoleLevelId = 1 });
        await _context.SaveChangesAsync();

        var act = () => new RegisterCandidateHandler(_context, _passwordHasher, _emailQueue, _config).Handle(CandidateCmd(), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("AUTH_EMAIL_ALREADY_EXISTS");
        (await _context.Users.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task DangKyUngVien_ChuaCoVaiTroUngVien_NemNotFound()
    {
        _context.Roles.Add(new Role { Id = 1, Name = "EMPLOYER", RoleLevelId = 1 });
        await _context.SaveChangesAsync();

        var act = () => new RegisterCandidateHandler(_context, _passwordHasher, _emailQueue, _config).Handle(CandidateCmd(), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("ROLE_NOT_FOUND");
        (await _context.Users.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("CANDIDATE")]
    [InlineData("Ứng viên")]
    public async Task DangKyUngVien_HopLe_TaoUserUngVienVaiTroVaQuyenKeThua(string roleName)
    {
        _context.Roles.AddRange(
            new Role { Id = 1, Name = "Super Admin", RoleLevelId = 1 },
            new Role { Id = 7, Name = roleName, RoleLevelId = 1 });
        _context.Sites.Add(new Site { Id = 3, Code = "HN", Name = "Hà Nội" });
        _context.RolePermissions.AddRange(
            new RolePermission { RoleId = 7, PermissionId = 1, DataScope = DataScope.OWN },
            new RolePermission { RoleId = 1, PermissionId = 2, DataScope = DataScope.ALL });
        await _context.SaveChangesAsync();

        var dto = await new RegisterCandidateHandler(_context, _passwordHasher, _emailQueue, _config).Handle(CandidateCmd(), CancellationToken.None);

        dto.Email.Should().Be("newcandidate@example.com");
        dto.Role.Should().Be(roleName);
        dto.Status.Should().Be("ACTIVE");

        var user = await _context.Users.SingleAsync(u => u.Id == dto.Id);
        user.Username.Should().Be("newcandidate@example.com");
        user.PasswordHash.Should().Be("HASH:Strong123");
        user.PhoneNumber.Should().Be("0912345678");
        user.FullName.Should().Be("Trần Thị B");
        user.RoleId.Should().Be(7);
        user.SiteId.Should().Be(3);
        user.AccountType.Should().Be(AccountType.User); // không bao giờ là Admin
        user.IsEmailVerified.Should().BeFalse();

        var candidate = await _context.Candidates.SingleAsync();
        candidate.Id.Should().Be(user.Id);
        candidate.FullName.Should().Be("Trần Thị B");
        (await _context.UserRoles.SingleAsync()).Should().BeEquivalentTo(new { UserId = user.Id, RoleId = 7 });
        // Chỉ kế thừa quyền của vai trò ứng viên, không lấy quyền vai trò khác
        var perms = await _context.UserPermissions.ToListAsync();
        perms.Should().ContainSingle();
        perms[0].Should().BeEquivalentTo(new { UserId = user.Id, PermissionId = 1, DataScope = DataScope.OWN, IsCustom = false });
    }

    [Fact]
    public async Task DangKyUngVien_ChuaCoSite_DungSiteMacDinh1()
    {
        _context.Roles.Add(new Role { Id = 1, Name = "CANDIDATE", RoleLevelId = 1 });
        await _context.SaveChangesAsync();

        var dto = await new RegisterCandidateHandler(_context, _passwordHasher, _emailQueue, _config).Handle(CandidateCmd(), CancellationToken.None);

        (await _context.Users.SingleAsync(u => u.Id == dto.Id)).SiteId.Should().Be(1);
        (await _context.UserPermissions.CountAsync()).Should().Be(0);
    }

    // AUTH-UT-039
    [Fact]
    public async Task DangKyUngVien_HoTenVaSoDienThoaiCoKhoangTrang_DuocTrim()
    {
        _context.Roles.Add(new Role { Id = 1, Name = "CANDIDATE", RoleLevelId = 1 });
        await _context.SaveChangesAsync();

        await new RegisterCandidateHandler(_context, _passwordHasher, _emailQueue, _config)
            .Handle(new RegisterCandidateCommand("an@example.com", "Strong123", " 0901234567 ", "  An  "), CancellationToken.None);

        var user = await _context.Users.AsNoTracking().SingleAsync();
        user.FullName.Should().Be("An");
        user.PhoneNumber.Should().Be("0901234567");
        var candidate = await _context.Candidates.AsNoTracking().SingleAsync();
        candidate.FullName.Should().Be("An");
    }

    // ================= RegisterEmployer =================

    private static RegisterEmployerCommand EmployerCmd(string company = "  FPT Software ") =>
        new(" HR@Fpt.com ", "Strong123", " Lê Văn C ", " 0987654321 ", " Trưởng phòng ", company);

    [Fact]
    public async Task DangKyNhaTuyenDung_EmailDaTonTai_NemConflictVaKhongTaoCongTy()
    {
        SeedExistingUser("hr@fpt.com");
        _context.Roles.Add(new Role { Id = 2, Name = "EMPLOYER", RoleLevelId = 1 });
        await _context.SaveChangesAsync();

        var act = () => new RegisterEmployerHandler(_context, _passwordHasher, _emailQueue, _config).Handle(EmployerCmd(), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("AUTH_EMAIL_ALREADY_EXISTS");
        (await _context.Companies.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DangKyNhaTuyenDung_ChuaCoVaiTroNhaTuyenDung_NemNotFoundVaKhongTaoCongTy()
    {
        _context.Roles.Add(new Role { Id = 1, Name = "CANDIDATE", RoleLevelId = 1 });
        await _context.SaveChangesAsync();

        var act = () => new RegisterEmployerHandler(_context, _passwordHasher, _emailQueue, _config).Handle(EmployerCmd(), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("ROLE_NOT_FOUND");
        (await _context.Companies.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("EMPLOYER")]
    [InlineData("Nhà tuyển dụng")]
    public async Task DangKyNhaTuyenDung_HopLe_TaoCongTyNhapChoDuyetVaUserChoPheDuyet(string roleName)
    {
        _context.Roles.Add(new Role { Id = 2, Name = roleName, RoleLevelId = 1 });
        _context.Sites.Add(new Site { Id = 4, Code = "HCM", Name = "Hồ Chí Minh" });
        _context.RolePermissions.AddRange(
            new RolePermission { RoleId = 2, PermissionId = 1, DataScope = DataScope.SITE },
            new RolePermission { RoleId = 2, PermissionId = 2, DataScope = DataScope.SITE });
        await _context.SaveChangesAsync();

        var dto = await new RegisterEmployerHandler(_context, _passwordHasher, _emailQueue, _config).Handle(EmployerCmd(), CancellationToken.None);

        dto.Email.Should().Be("hr@fpt.com");
        dto.Role.Should().Be(roleName);
        dto.Status.Should().Be("PENDING_APPROVAL");

        var company = await _context.Companies.SingleAsync();
        company.Name.Should().Be("FPT Software");
        company.Code.Should().MatchRegex("^COM_[0-9A-F]{8}$");
        company.VerificationStatus.Should().Be(CompanyVerificationStatus.DRAFT);
        company.IsVerified.Should().BeFalse();
        company.IsActive.Should().BeTrue();

        var user = await _context.Users.SingleAsync(u => u.Id == dto.Id);
        user.FullName.Should().Be("Lê Văn C");
        user.PhoneNumber.Should().Be("0987654321");
        user.SiteId.Should().Be(4);
        user.RoleId.Should().Be(2);
        user.AccountType.Should().Be(AccountType.User);
        user.PasswordHash.Should().Be("HASH:Strong123");

        var employer = await _context.Employers.SingleAsync();
        employer.UserId.Should().Be(user.Id);
        employer.CompanyId.Should().Be(company.Id);
        employer.Position.Should().Be("Trưởng phòng");
        employer.RoleInCompany.Should().Be(RoleInCompany.OWNER);

        (await _context.UserRoles.SingleAsync()).RoleId.Should().Be(2);
        (await _context.UserPermissions.Where(p => p.UserId == user.Id).Select(p => p.PermissionId).ToListAsync())
            .Should().BeEquivalentTo([1, 2]);
    }

    [Fact]
    public async Task DangKyNhaTuyenDung_TenCongTyTrungCongTyCoSan_LuonTaoCongTyMoiKhongGanVaoCongTyCu()
    {
        _context.Roles.Add(new Role { Id = 2, Name = "EMPLOYER", RoleLevelId = 1 });
        _context.Companies.Add(new Company { Id = 50, Code = "FPT", Name = "FPT Software", IsVerified = true, VerificationStatus = CompanyVerificationStatus.VERIFIED });
        await _context.SaveChangesAsync();

        await new RegisterEmployerHandler(_context, _passwordHasher, _emailQueue, _config).Handle(EmployerCmd("FPT Software"), CancellationToken.None);

        var employer = await _context.Employers.SingleAsync();
        employer.CompanyId.Should().NotBe(50);
        (await _context.Companies.CountAsync()).Should().Be(2);
        (await _context.Users.SingleAsync()).SiteId.Should().Be(1); // chưa có site -> mặc định 1
    }

    // ================= GoogleLogin (nhánh không gọi mạng) =================

    private GoogleLoginCommandHandler GoogleHandler(IGoogleTokenValidator? validator = null) => new(
        _context, Substitute.For<IJwtService>(), _passwordHasher,
        NullLogger<GoogleLoginCommandHandler>.Instance, Substitute.For<ICurrentUserService>(),
        validator ?? Substitute.For<IGoogleTokenValidator>());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DangNhapGoogle_ThieuGoogleToken_NemBadRequestVaKhongTaoUser(string? token)
    {
        var act = () => GoogleHandler().Handle(new GoogleLoginCommand("victim@example.com", token, "Victim", null), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("GOOGLE_TOKEN_REQUIRED");
        (await _context.Users.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DangNhapGoogle_LoiKhongMongDoiKhiXacThuc_NemUnauthorizedChungKhongLoChiTiet()
    {
        var validator = Substitute.For<IGoogleTokenValidator>();
        validator.ValidateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<GoogleTokenPayload>(_ => throw new InvalidOperationException("secret-internal-cancel-detail"));

        var act = () => GoogleHandler(validator).Handle(new GoogleLoginCommand("victim@example.com", "some-token", "Victim", null), CancellationToken.None);

        var ex = (await act.Should().ThrowAsync<UnauthorizedException>()).Which;
        ex.Code.Should().Be("GOOGLE_AUTH_FAILED");
        ex.Message.Should().NotContain("secret-internal", "không trả thông điệp exception nội bộ về client");
        (await _context.Users.CountAsync()).Should().Be(0);
    }

    [Fact]
    public void LenhDangNhapGoogle_GiuNguyenDuLieuClientGui()
    {
        var cmd = new GoogleLoginCommand("a@example.com", "tok", "Tên", "pic.png");
        var (email, token, name, avatar) = cmd;

        (email, token, name, avatar).Should().Be(("a@example.com", "tok", "Tên", "pic.png"));
        cmd.Should().Be(new GoogleLoginCommand("a@example.com", "tok", "Tên", "pic.png"));
        (cmd with { GoogleToken = "khac" }).Should().NotBe(cmd);
    }
}
