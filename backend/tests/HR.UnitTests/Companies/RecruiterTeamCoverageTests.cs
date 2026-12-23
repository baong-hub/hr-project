using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Companies.Team;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;

namespace HR.UnitTests.Companies;

public class RecruiterTeamCoverageTests : IDisposable
{
    private const int OwnerUserId = 1;
    private const int RecruiterUserId = 2;
    private const int HrManagerUserId = 5;
    private const int OtherOwnerUserId = 3;
    private const int OtherRecruiterUserId = 4;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly IEmailService _emailService = Substitute.For<IEmailService>();
    private readonly IPasswordHasher _passwordHasher = Substitute.For<IPasswordHasher>();
    private readonly ISessionValidationService _sessionValidation = Substitute.For<ISessionValidationService>();

    public RecruiterTeamCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _passwordHasher.Hash(Arg.Any<string>()).Returns("hashed");
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    // Công ty 1: chủ (user 1, employer 10), NTD (user 2, employer 11);
    // Công ty 2: chủ (user 3, employer 20), NTD (user 4, employer 21)
    private async Task SeedTwoCompaniesAsync(bool withHrManager = false)
    {
        _context.Companies.AddRange(
            new Company { Id = 1, Code = "C1", Name = "Công ty <Một>", Industry = "IT", SizeRange = "10-50", Address = "HN", AddressList = "HN" },
            new Company { Id = 2, Code = "C2", Name = "Công ty Hai", Industry = "IT", SizeRange = "10-50", Address = "HCM", AddressList = "HCM" });
        _context.Users.AddRange(
            NewUser(OwnerUserId, "owner1@test.com", "Chủ Một"),
            NewUser(RecruiterUserId, "rec1@test.com", null),
            NewUser(OtherOwnerUserId, "owner2@test.com", "Chủ Hai"),
            NewUser(OtherRecruiterUserId, "rec2@test.com", "NTD Hai"));
        _context.Employers.AddRange(
            new Employer { Id = 10, UserId = OwnerUserId, CompanyId = 1, RoleInCompany = RoleInCompany.OWNER, Position = "CEO" },
            new Employer { Id = 11, UserId = RecruiterUserId, CompanyId = 1, RoleInCompany = RoleInCompany.RECRUITER },
            new Employer { Id = 20, UserId = OtherOwnerUserId, CompanyId = 2, RoleInCompany = RoleInCompany.OWNER },
            new Employer { Id = 21, UserId = OtherRecruiterUserId, CompanyId = 2, RoleInCompany = RoleInCompany.RECRUITER });
        if (withHrManager)
        {
            _context.Users.Add(NewUser(HrManagerUserId, "hrm1@test.com", "Trưởng NS"));
            _context.Employers.Add(new Employer { Id = 12, UserId = HrManagerUserId, CompanyId = 1, RoleInCompany = RoleInCompany.HR_MANAGER });
        }
        await _context.SaveChangesAsync();
    }

    private static User NewUser(int id, string email, string? fullName) =>
        new() { Id = id, Username = email, Email = email, FullName = fullName, PasswordHash = "x", PhoneNumber = "0900000000" };

    private async Task AddSubscriptionAsync(int companyId, SubscriptionPlan plan)
    {
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = companyId,
            PlanName = plan,
            StartDate = DateTime.Today.AddDays(-1),
            EndDate = DateTime.Today.AddDays(30)
        });
        await _context.SaveChangesAsync();
    }

    private async Task SeedRecruiterRoleAsync()
    {
        _context.Sites.Add(new Site { Id = 7, Code = "MAIN", Name = "Main", CompanyId = 1 });
        _context.Roles.Add(new Role { Id = 3, Name = "Nhà tuyển dụng" });
        _context.RolePermissions.AddRange(
            new RolePermission { RoleId = 3, PermissionId = 100, DataScope = DataScope.OWN },
            new RolePermission { RoleId = 3, PermissionId = 101, DataScope = DataScope.ALL },
            new RolePermission { RoleId = 99, PermissionId = 102, DataScope = DataScope.ALL });
        await _context.SaveChangesAsync();
    }

    private void LoginAs(int userId) => _currentUser.UserId.Returns(userId);

    private AddRecruiterCommandHandler CreateAddHandler(Dictionary<string, string?>? settings = null) =>
        new(_context, _currentUser, _passwordHasher, _emailService,
            new ConfigurationBuilder().AddInMemoryCollection(settings ?? new()).Build());

    private RemoveRecruiterCommandHandler CreateRemoveHandler() => new(_context, _currentUser, _sessionValidation);

    // ===== Validator =====

    [Fact]
    public void AddRecruiterValidator_DuLieuHopLe_KhongCoLoi()
    {
        new AddRecruiterValidator().Validate(new AddRecruiterCommand("Nguyễn Văn B", "b@test.com", null))
            .IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("", "b@test.com", null, "FullName")]
    [InlineData("B", "", null, "Email")]
    [InlineData("B", "khong-hop-le", null, "Email")]
    public void AddRecruiterValidator_DuLieuKhongHopLe_BaoLoi(string fullName, string email, string? position, string field)
    {
        var result = new AddRecruiterValidator().Validate(new AddRecruiterCommand(fullName, email, position));

        result.Errors.Should().Contain(e => e.PropertyName == field);
    }

    [Fact]
    public void AddRecruiterValidator_VuotDoDaiToiDa_BaoLoi()
    {
        var result = new AddRecruiterValidator().Validate(
            new AddRecruiterCommand(new string('a', 101), new string('a', 250) + "@b.com", new string('p', 101)));

        result.Errors.Select(e => e.PropertyName).Should().Contain(["FullName", "Email", "Position"]);
    }

    // ===== GetMyRecruiterTeam =====

    [Fact]
    public async Task GetMyRecruiterTeam_ChuDoanhNghiep_ChiThayThanhVienCongTyMinhVaChuDungDau()
    {
        await SeedTwoCompaniesAsync();
        LoginAs(RecruiterUserId);

        var result = await new GetMyRecruiterTeamQueryHandler(_context, _currentUser).Handle(new GetMyRecruiterTeamQuery(), CancellationToken.None);

        // Không có gói -> FREE (1 tài khoản); NTD thường không được quản lý
        result.MaxRecruiters.Should().Be(1);
        result.CanManage.Should().BeFalse();
        result.Members.Select(m => m.EmployerId).Should().Equal(10, 11);
        var owner = result.Members[0];
        owner.RoleInCompany.Should().Be("OWNER");
        owner.FullName.Should().Be("Chủ Một");
        owner.Position.Should().Be("CEO");
        owner.IsMe.Should().BeFalse();
        var me = result.Members[1];
        me.IsMe.Should().BeTrue();
        me.FullName.Should().Be("rec1@test.com"); // không có họ tên -> dùng email
        me.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task GetMyRecruiterTeam_CoGoiPro_TraVeHanMucCuaGoiVaQuyenQuanLy()
    {
        await SeedTwoCompaniesAsync();
        await AddSubscriptionAsync(1, SubscriptionPlan.PRO);
        LoginAs(OwnerUserId);

        var result = await new GetMyRecruiterTeamQueryHandler(_context, _currentUser).Handle(new GetMyRecruiterTeamQuery(), CancellationToken.None);

        result.MaxRecruiters.Should().Be(5);
        result.CanManage.Should().BeTrue();
        result.Members.Should().HaveCount(2).And.OnlyContain(m => m.UserId == OwnerUserId || m.UserId == RecruiterUserId);
    }

    [Fact]
    public async Task GetMyRecruiterTeam_KhongPhaiNhaTuyenDung_NemForbidden()
    {
        await SeedTwoCompaniesAsync();
        LoginAs(999);

        var act = () => new GetMyRecruiterTeamQueryHandler(_context, _currentUser).Handle(new GetMyRecruiterTeamQuery(), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("COMPANY_REQUIRED");
    }

    [Fact]
    public async Task GetMyRecruiterTeam_EmployerChuaGanCongTy_NemForbidden()
    {
        _context.Users.Add(NewUser(8, "lonely@test.com", "Lẻ loi"));
        _context.Employers.Add(new Employer { Id = 80, UserId = 8, CompanyId = null });
        await _context.SaveChangesAsync();
        LoginAs(8);

        var act = () => new GetMyRecruiterTeamQueryHandler(_context, _currentUser).Handle(new GetMyRecruiterTeamQuery(), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    // ===== AddRecruiter =====

    [Fact]
    public async Task AddRecruiter_NhaTuyenDungThuong_NemForbidden()
    {
        await SeedTwoCompaniesAsync();
        await AddSubscriptionAsync(1, SubscriptionPlan.PRO);
        await SeedRecruiterRoleAsync();
        LoginAs(RecruiterUserId);

        var act = () => CreateAddHandler().Handle(new AddRecruiterCommand("Mới", "new@test.com", null), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("TEAM_MANAGE_FORBIDDEN");
        (await _context.Users.AnyAsync(u => u.Email == "new@test.com")).Should().BeFalse();
    }

    [Fact]
    public async Task AddRecruiter_GoiFreeDaDuThanhVien_NemForbiddenHanMuc()
    {
        await SeedTwoCompaniesAsync();
        await SeedRecruiterRoleAsync();
        LoginAs(OwnerUserId);

        var act = () => CreateAddHandler().Handle(new AddRecruiterCommand("Mới", "new@test.com", null), CancellationToken.None);

        var ex = await act.Should().ThrowAsync<ForbiddenException>();
        ex.Which.Code.Should().Be("PLAN_RECRUITER_LIMIT_REACHED");
        ex.Which.Message.Should().Contain("FREE").And.Contain("hiện có 2");
    }

    [Fact]
    public async Task AddRecruiter_ThanhVienBiVoHieuHoa_KhongTinhVaoHanMuc()
    {
        // Gói PRO 5 tài khoản: công ty 1 có 5 thành viên nhưng 1 người đã bị vô hiệu hóa -> vẫn thêm được
        await SeedTwoCompaniesAsync();
        await AddSubscriptionAsync(1, SubscriptionPlan.PRO);
        await SeedRecruiterRoleAsync();
        for (var i = 30; i < 33; i++)
        {
            _context.Users.Add(NewUser(i, $"m{i}@test.com", $"Thành viên {i}"));
            _context.Employers.Add(new Employer { Id = i, UserId = i, CompanyId = 1 });
        }
        await _context.SaveChangesAsync();
        (await _context.Users.FindAsync(32))!.IsActive = false;
        await _context.SaveChangesAsync();
        LoginAs(OwnerUserId);

        var result = await CreateAddHandler().Handle(new AddRecruiterCommand("Mới", "new@test.com", null), CancellationToken.None);

        result.Email.Should().Be("new@test.com");
    }

    [Fact]
    public async Task AddRecruiter_EmailDaTonTai_NemConflict()
    {
        await SeedTwoCompaniesAsync();
        await AddSubscriptionAsync(1, SubscriptionPlan.PRO);
        await SeedRecruiterRoleAsync();
        LoginAs(OwnerUserId);

        // Email của NTD công ty khác, viết hoa + khoảng trắng vẫn bị phát hiện trùng
        var act = () => CreateAddHandler().Handle(new AddRecruiterCommand("Trùng", "  REC2@test.com ", null), CancellationToken.None);

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("AUTH_EMAIL_ALREADY_EXISTS");
    }

    [Fact]
    public async Task AddRecruiter_ChuaCoVaiTroNhaTuyenDung_NemNotFound()
    {
        await SeedTwoCompaniesAsync();
        await AddSubscriptionAsync(1, SubscriptionPlan.PRO);
        LoginAs(OwnerUserId);

        var act = () => CreateAddHandler().Handle(new AddRecruiterCommand("Mới", "new@test.com", null), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("ROLE_NOT_FOUND");
    }

    [Fact]
    public async Task AddRecruiter_HopLe_TaoTaiKhoanNhaTuyenDungVaGuiEmailDatMatKhau()
    {
        await SeedTwoCompaniesAsync(withHrManager: true);
        await AddSubscriptionAsync(1, SubscriptionPlan.PRO);
        await SeedRecruiterRoleAsync();
        LoginAs(HrManagerUserId); // trưởng nhân sự cũng được thêm thành viên
        var handler = CreateAddHandler(new() { ["Frontend:BaseUrl"] = "https://hr.example.vn/" });

        var result = await handler.Handle(new AddRecruiterCommand("  Lê Thị C  ", " New.Member@Test.com ", "  Chuyên viên  "), CancellationToken.None);

        // Kết quả trả về
        result.FullName.Should().Be("Lê Thị C");
        result.Email.Should().Be("new.member@test.com");
        result.Position.Should().Be("Chuyên viên");
        result.RoleInCompany.Should().Be("RECRUITER");
        result.IsActive.Should().BeTrue();
        result.IsMe.Should().BeFalse();

        // Tài khoản: email chuẩn hóa, vai trò NTD, site mặc định, token đặt mật khẩu 72 giờ
        var user = await _context.Users.SingleAsync(u => u.Email == "new.member@test.com");
        result.UserId.Should().Be(user.Id);
        user.Username.Should().Be("new.member@test.com");
        user.RoleId.Should().Be(3);
        user.SiteId.Should().Be(7);
        user.PasswordHash.Should().Be("hashed");
        user.IsEmailVerified.Should().BeTrue();
        user.Status.Should().Be(UserStatus.ACTIVE);
        user.PasswordResetToken.Should().MatchRegex("^[0-9A-F]{64}$");
        user.PasswordResetTokenExpiresAt.Should().BeCloseTo(DateTime.UtcNow.AddHours(72), TimeSpan.FromMinutes(1));

        // Thuộc đúng công ty của người thêm
        var employer = await _context.Employers.SingleAsync(e => e.UserId == user.Id);
        result.EmployerId.Should().Be(employer.Id);
        employer.CompanyId.Should().Be(1);
        employer.RoleInCompany.Should().Be(RoleInCompany.RECRUITER);

        // Sao chép quyền của vai trò NTD (không lấy quyền của vai trò khác)
        (await _context.UserRoles.SingleAsync(ur => ur.UserId == user.Id)).RoleId.Should().Be(3);
        var perms = await _context.UserPermissions.Where(p => p.UserId == user.Id).OrderBy(p => p.PermissionId).ToListAsync();
        perms.Select(p => (p.PermissionId, p.DataScope, p.IsCustom)).Should().Equal(
            (100, DataScope.OWN, false), (101, DataScope.ALL, false));

        // Email mời có link đặt mật khẩu (bỏ dấu / cuối base URL) và tên công ty đã mã hóa HTML
        await _emailService.Received(1).SendEmailAsync(
            "new.member@test.com",
            "[HR Portal] Lời mời tham gia đội tuyển dụng Công ty <Một>",
            Arg.Is<string>(b => b.Contains("https://hr.example.vn/auth/reset-password?token=") && b.Contains("&email=new.member%40test.com")
                && b.Contains("&lt;Một&gt;") && !b.Contains("<Một>") && b.Contains("Thị C")),
            CancellationToken.None);
        // [BUG-AUTH-03] DB lưu SHA-256 của token trong link mời
        var body = (string)_emailService.ReceivedCalls().Single(c => c.GetMethodInfo().Name == "SendEmailAsync").GetArguments()[2]!;
        var sentToken = System.Text.RegularExpressions.Regex.Match(body, @"token=([0-9A-F]+)").Groups[1].Value;
        sentToken.Should().MatchRegex("^[0-9A-F]{64}$");
        user.PasswordResetToken.Should().Be(HR.Application.Common.Security.TokenHasher.Hash(sentToken));
    }

    [Fact]
    public async Task AddRecruiter_KhongCauHinhFrontend_DungUrlMacDinhVaPositionNull()
    {
        await SeedTwoCompaniesAsync();
        await AddSubscriptionAsync(1, SubscriptionPlan.PRO);
        await SeedRecruiterRoleAsync();
        LoginAs(OwnerUserId);

        var result = await CreateAddHandler().Handle(new AddRecruiterCommand("D", "d@test.com", null), CancellationToken.None);

        result.Position.Should().BeNull();
        await _emailService.Received(1).SendEmailAsync(
            "d@test.com", Arg.Any<string>(),
            Arg.Is<string>(b => b.Contains("http://localhost:5173/auth/reset-password?token=")),
            Arg.Any<CancellationToken>());
    }

    // ===== RemoveRecruiter =====

    [Fact]
    public async Task RemoveRecruiter_NhaTuyenDungThuong_NemForbidden()
    {
        await SeedTwoCompaniesAsync(withHrManager: true);
        LoginAs(RecruiterUserId);

        var act = () => CreateRemoveHandler().Handle(new RemoveRecruiterCommand(12), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("TEAM_MANAGE_FORBIDDEN");
        (await _context.Users.FindAsync(HrManagerUserId))!.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task RemoveRecruiter_ThanhVienCongTyKhac_NemNotFoundVaKhongDoiDuLieu()
    {
        // Chủ công ty 1 không được xóa NTD của công ty 2
        await SeedTwoCompaniesAsync();
        LoginAs(OwnerUserId);

        var act = () => CreateRemoveHandler().Handle(new RemoveRecruiterCommand(21), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("EMPLOYER_NOT_FOUND");
        var other = await _context.Employers.Include(e => e.User).SingleAsync(e => e.Id == 21);
        other.DeletedAt.Should().BeNull();
        other.User.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task RemoveRecruiter_EmployerKhongTonTai_NemNotFound()
    {
        await SeedTwoCompaniesAsync();
        LoginAs(OwnerUserId);

        var act = () => CreateRemoveHandler().Handle(new RemoveRecruiterCommand(999), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData(OwnerUserId, 10)]      // chủ tự xóa mình
    [InlineData(HrManagerUserId, 12)]  // trưởng NS tự xóa mình
    [InlineData(HrManagerUserId, 10)]  // trưởng NS xóa chủ doanh nghiệp
    public async Task RemoveRecruiter_XoaChinhMinhHoacChu_NemBadRequest(int actorUserId, int targetEmployerId)
    {
        await SeedTwoCompaniesAsync(withHrManager: true);
        LoginAs(actorUserId);

        var act = () => CreateRemoveHandler().Handle(new RemoveRecruiterCommand(targetEmployerId), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("TEAM_CANNOT_REMOVE");
        (await _context.Employers.FindAsync(targetEmployerId))!.DeletedAt.Should().BeNull();
    }

    [Fact]
    public async Task RemoveRecruiter_HopLe_VoHieuHoaTaiKhoanVaThuHoiMoiPhien()
    {
        await SeedTwoCompaniesAsync();
        _context.UserSessions.AddRange(
            new UserSession { SessionId = "s-a", UserId = RecruiterUserId, ExpiresAt = DateTime.Now.AddDays(1) },
            new UserSession { SessionId = "s-b", UserId = RecruiterUserId, ExpiresAt = DateTime.Now.AddDays(1) },
            new UserSession { SessionId = "s-owner", UserId = OwnerUserId, ExpiresAt = DateTime.Now.AddDays(1) });
        _context.RefreshTokens.AddRange(
            new RefreshToken { UserId = RecruiterUserId, Token = "rt-1", ExpiresAt = DateTime.Now.AddDays(7) },
            new RefreshToken { UserId = OwnerUserId, Token = "rt-owner", ExpiresAt = DateTime.Now.AddDays(7) });
        await _context.SaveChangesAsync();
        LoginAs(OwnerUserId);

        var result = await CreateRemoveHandler().Handle(new RemoveRecruiterCommand(11), CancellationToken.None);

        result.Should().BeTrue();
        // Xóa mềm employer (biến khỏi truy vấn thường) + khóa tài khoản
        (await _context.Employers.AnyAsync(e => e.Id == 11)).Should().BeFalse();
        var removed = await _context.Employers.IgnoreQueryFilters().Include(e => e.User).SingleAsync(e => e.Id == 11);
        removed.DeletedAt.Should().NotBeNull();
        removed.DeletedBy.Should().Be(OwnerUserId);
        removed.User.IsActive.Should().BeFalse();

        // Mọi phiên / refresh token của người bị xóa bị thu hồi, của chủ thì giữ nguyên
        var sessions = await _context.UserSessions.ToListAsync();
        sessions.Where(s => s.UserId == RecruiterUserId).Should().OnlyContain(s => s.IsRevoked && s.RevokedBy == OwnerUserId);
        sessions.Single(s => s.SessionId == "s-owner").IsRevoked.Should().BeFalse();
        (await _context.RefreshTokens.SingleAsync(t => t.Token == "rt-1")).IsRevoked.Should().BeTrue();
        (await _context.RefreshTokens.SingleAsync(t => t.Token == "rt-owner")).IsRevoked.Should().BeFalse();
        _sessionValidation.Received(1).InvalidateSessionCache("s-a");
        _sessionValidation.Received(1).InvalidateSessionCache("s-b");
        _sessionValidation.DidNotReceive().InvalidateSessionCache("s-owner");
    }

    // COMP-UT-061
    [Fact]
    public async Task GetMyRecruiterTeam_ThanhVienDaBiXoa_KhongHienThi()
    {
        await SeedTwoCompaniesAsync();
        (await _context.Employers.FindAsync(11))!.DeletedAt = DateTime.Now;
        await _context.SaveChangesAsync();
        LoginAs(OwnerUserId);

        var result = await new GetMyRecruiterTeamQueryHandler(_context, _currentUser).Handle(new GetMyRecruiterTeamQuery(), CancellationToken.None);

        result.Members.Select(m => m.EmployerId).Should().Equal(10);
    }

    // COMP-UT-072
    [Fact]
    public async Task AddRecruiter_GuiEmailLoi_VanTaoThanhVien()
    {
        await SeedTwoCompaniesAsync();
        await AddSubscriptionAsync(1, SubscriptionPlan.PRO);
        await SeedRecruiterRoleAsync();
        LoginAs(OwnerUserId);
        // EmailService.SendEmailAsync là hàm async: lỗi SMTP nằm trong Task trả về (handler không await)
        _emailService.SendEmailAsync(default!, default!, default!, default)
            .ReturnsForAnyArgs(Task.FromException<bool>(new InvalidOperationException("SMTP down")));

        var result = await CreateAddHandler().Handle(new AddRecruiterCommand("Người mới", "moi@test.com", null), CancellationToken.None);

        result.Email.Should().Be("moi@test.com");
        (await _context.Employers.AnyAsync(e => e.User.Email == "moi@test.com" && e.CompanyId == 1)).Should().BeTrue();
        await _emailService.ReceivedWithAnyArgs(1).SendEmailAsync(default!, default!, default!, default);
    }
}
