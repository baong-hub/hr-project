using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Users;
using HR.Application.Users.Commands;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.UnitTests.UserRoles;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Users;

/// <summary>Danh sách / chi tiết tài khoản theo phạm vi dữ liệu, xuất và ẩn danh dữ liệu cá nhân (Nghị định 13/2023).</summary>
public class UserQueriesAndPrivacyTests : RbacTestBase
{
    // ───────────── GetUsers ─────────────

    private GetUsersQueryHandler ListHandler() => new(Context, CurrentUser);

    private void SeedUsers()
    {
        AddUser(100, CandidateRoleId, HanoiSiteId);
        AddUser(101, EmployerRoleId, HanoiSiteId, CandidateRoleId);
        AddUser(102, ManagerRoleId, HcmSiteId);
    }

    [Fact]
    public async Task GetUsers_PhamViAll_ThayTatCaMoiNhatTruocKemVaiTro()
    {
        SeedUsers();

        var result = await ListHandler().Handle(new GetUsersQuery(null), CancellationToken.None);

        result.Items.Select(u => u.Id).Should().Equal(102, 101, 100);
        result.Meta.Total.Should().Be(3);
        var employer = result.Items.Single(u => u.Id == 101);
        employer.SiteName.Should().Be("Hà Nội");
        employer.Roles.Should().BeEquivalentTo("Nhà tuyển dụng", "Ứng viên");
        employer.RoleIds.Should().BeEquivalentTo([EmployerRoleId, CandidateRoleId]);
    }

    [Fact]
    public async Task GetUsers_PhamViAllLocTheoChiNhanh()
    {
        SeedUsers();

        var result = await ListHandler().Handle(new GetUsersQuery(null, SiteId: HcmSiteId), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Id.Should().Be(102);
    }

    [Theory]
    [InlineData("U101", 101)]                 // tên đăng nhập, không phân biệt hoa thường
    [InlineData("nhân viên 102", 102)]        // họ tên
    [InlineData("u100@example", 100)]         // email
    [InlineData("0900000001", 101)]           // số điện thoại
    public async Task GetUsers_TimKiemNhieuTruong(string keyword, int expectedId)
    {
        SeedUsers();

        var result = await ListHandler().Handle(new GetUsersQuery($"  {keyword}  "), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Id.Should().Be(expectedId);
    }

    [Fact]
    public async Task GetUsers_PhamViSite_ChiThayChiNhanhCuaMinh()
    {
        SeedUsers();
        CurrentUser.GetDataScope("user-role:view").Returns(DataScope.SITE);

        var result = await ListHandler().Handle(new GetUsersQuery(null), CancellationToken.None);

        result.Items.Select(u => u.Id).Should().BeEquivalentTo([100, 101]);
    }

    [Fact]
    public async Task GetUsers_PhamViSiteXemChiNhanhKhongDuocPhep_KhongThayGi()
    {
        SeedUsers();
        CurrentUser.GetDataScope("user-role:view").Returns(DataScope.SITE);

        var result = await ListHandler().Handle(new GetUsersQuery(null, SiteId: HcmSiteId), CancellationToken.None);

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetUsers_PhamViSiteKhongXacDinhChiNhanh_DungDanhSachChiNhanhDuocPhep()
    {
        SeedUsers();
        CurrentUser.GetDataScope("user-role:view").Returns(DataScope.SITE);
        CurrentUser.SiteId.Returns(0);
        CurrentUser.AllowedSites.Returns(new[] { HcmSiteId });

        var result = await ListHandler().Handle(new GetUsersQuery(null), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Id.Should().Be(102);
    }

    [Fact]
    public async Task GetUsers_QuyenUserRoleChiOwn_DungPhamViCuaQuyenUserView()
    {
        SeedUsers();
        CurrentUser.GetDataScope("user-role:view").Returns(DataScope.OWN);
        CurrentUser.GetDataScope("user:view").Returns(DataScope.SITE);

        var result = await ListHandler().Handle(new GetUsersQuery(null), CancellationToken.None);

        result.Items.Should().OnlyContain(u => u.SiteId == HanoiSiteId);
    }

    [Theory]
    [InlineData(0, 0, 1, 20)]
    [InlineData(-5, 5000, 1, 200)]
    [InlineData(2, 2, 2, 2)]
    public async Task GetUsers_ThamSoPhanTrangKhongHopLe_DuocChuanHoa(int page, int pageSize, int expectedPage, int expectedPageSize)
    {
        SeedUsers();

        var result = await ListHandler().Handle(new GetUsersQuery(null, page, pageSize), CancellationToken.None);

        result.Meta.Page.Should().Be(expectedPage);
        result.Meta.PageSize.Should().Be(expectedPageSize);
    }

    // ───────────── GetUserById / GetUserDirectPermissions ─────────────

    [Fact]
    public async Task GetById_KhongTonTai_TraVeNull()
    {
        (await new GetUserByIdQueryHandler(Context).Handle(new GetUserByIdQuery(404), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task GetById_TraVeChiTietChiNhanhVaVaiTro()
    {
        AddUser(101, EmployerRoleId, HanoiSiteId, CandidateRoleId);
        Context.UserSites.AddRange(new UserSite { UserId = 101, SiteId = HanoiSiteId }, new UserSite { UserId = 101, SiteId = HcmSiteId });
        await Context.SaveChangesAsync();

        var dto = await new GetUserByIdQueryHandler(Context).Handle(new GetUserByIdQuery(101), CancellationToken.None);

        dto!.Username.Should().Be("u101");
        dto.AccountType.Should().Be("User");
        dto.SiteName.Should().Be("Hà Nội");
        dto.AccessibleSiteIds.Should().BeEquivalentTo([HanoiSiteId, HcmSiteId]);
        dto.RoleIds.Should().BeEquivalentTo([EmployerRoleId, CandidateRoleId]);
        dto.SipPassword.Should().BeNull("không bao giờ trả mật khẩu ra ngoài");
    }

    [Fact]
    public async Task GetDirectPermissions_ChiTraQuyenCuaTaiKhoanDo()
    {
        AddUser(100, CandidateRoleId);
        AddUser(101, CandidateRoleId);
        Context.UserPermissions.AddRange(
            new UserPermission { UserId = 100, PermissionId = PermReportsView, DataScope = DataScope.SITE, IsCustom = true },
            new UserPermission { UserId = 101, PermissionId = PermJobsCreate, DataScope = DataScope.ALL });
        await Context.SaveChangesAsync();

        var result = await new GetUserDirectPermissionsQueryHandler(Context).Handle(new GetUserDirectPermissionsQuery(100), CancellationToken.None);

        result.Should().ContainSingle().Which.Should().Be(new UserDirectPermissionDto(PermReportsView, "SITE"));
    }

    // ───────────── ExportUserData (quyền được sao chép dữ liệu) ─────────────

    private void SeedCandidateData()
    {
        var user = AddUser(100, CandidateRoleId);
        user.Username = "levanc.dev";
        user.PhoneNumber = "0901234567";
        user.Phone = "0987654321";
        user.Address = "12 Nguyễn Trãi, Thanh Xuân, Hà Nội";
        user.AvatarUrl = "/uploads/avatars/100/avatar.png";
        user.GoogleId = "google-oauth-sub-1234567890";
        user.EmailVerificationToken = "verify-token-abc";
        user.EmailVerificationTokenExpiresAt = DateTime.UtcNow.AddDays(1);
        user.PasswordResetToken = "reset-token-xyz";
        user.PasswordResetTokenExpiresAt = DateTime.UtcNow.AddHours(1);
        var company = new Company { Id = 1, Name = "VNG Tech" };
        var job = new Job { Id = 5, CompanyId = 1, EmployerId = 10, Title = "Senior .NET Developer", Company = company };
        Context.AddRange(company, job);
        Context.Candidates.Add(new Candidate
        {
            Id = 100, FullName = "Nhân viên 100", Objective = "Trở thành kiến trúc sư phần mềm",
            ExperienceSummary = "5 năm .NET", Skills = "C#, SQL", AvatarUrl = "/uploads/a.png",
            BirthDate = new DateTime(1995, 3, 8), Gender = Gender.MALE, VisibilityStatus = CandidateVisibilityStatus.PUBLIC
        });
        Context.CandidateEducations.Add(new CandidateEducation { CandidateId = 100, SchoolName = "ĐH Bách khoa", Major = "CNTT" });
        Context.Applications.AddRange(
            new ApplicationEntity { Id = 50, JobId = 5, CandidateId = 100, Status = ApplicationStatus.INTERVIEW, CreatedAt = DateTime.Now.AddDays(-2) },
            new ApplicationEntity { Id = 51, JobId = 5, CandidateId = 100, Status = ApplicationStatus.APPLIED, CreatedAt = DateTime.Now, DeletedAt = DateTime.Now });
        Context.SavedJobs.Add(new SavedJob { CandidateId = 100, JobId = 5 });
        Context.SaveChanges();
    }

    [Fact]
    public async Task Export_TaiKhoanKhongTonTai_TraVeNull()
    {
        (await new ExportUserDataHandler(Context).Handle(new ExportUserDataQuery(404), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task Export_UngVien_GomHoSoDonUngTuyenChuaXoaVaViecDaLuu()
    {
        SeedCandidateData();

        var result = await new ExportUserDataHandler(Context).Handle(new ExportUserDataQuery(100), CancellationToken.None);

        result!.Email.Should().Be("u100@example.com");
        result.PhoneNumber.Should().Be("0901234567");
        result.Phone.Should().Be("0987654321", "bản sao phải gồm mọi số điện thoại đang lưu");
        result.Address.Should().Be("12 Nguyễn Trãi, Thanh Xuân, Hà Nội");
        result.CandidateProfile.Should().NotBeNull();
        result.CandidateProfile!.ToString().Should().Contain("Trở thành kiến trúc sư phần mềm")
            .And.Contain("1995").And.Contain("MALE");
        result.Applications.Should().ContainSingle("đơn đã xóa mềm không được xuất");
        result.SavedJobs.Should().ContainSingle();
        result.LegalNotice.Should().Contain("13/2023/NĐ-CP");
        DateTimeOffset.Parse(result.ExportedAt).UtcDateTime.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Export_TaiKhoanKhongPhaiUngVien_KhongCoHoSo()
    {
        AddUser(100, EmployerRoleId);

        var result = await new ExportUserDataHandler(Context).Handle(new ExportUserDataQuery(100), CancellationToken.None);

        result!.CandidateProfile.Should().BeNull();
        result.Applications.Should().BeEmpty();
    }

    // ───────────── AnonymizeUser (quyền được xóa dữ liệu) ─────────────

    private readonly IStorageService _storage = Substitute.For<IStorageService>();

    private readonly ISessionValidationService _sessionValidation = Substitute.For<ISessionValidationService>();

    private AnonymizeUserHandler AnonHandler() =>
        new(Context, _storage, Microsoft.Extensions.Logging.Abstractions.NullLogger<AnonymizeUserHandler>.Instance, _sessionValidation);

    // USER-UT-070 [BUG-USER-02]
    [Fact]
    public async Task Anonymize_XoaFileCvVaAnhDaiDienKhoiDia()
    {
        SeedCandidateData();
        Context.CandidateCvs.AddRange(
            new CandidateCv { CandidateId = 100, CvTitle = "CV 1", FileUrl = "/uploads/cvs/cv1.pdf" },
            new CandidateCv { CandidateId = 100, CvTitle = "CV 2", FileUrl = "/uploads/cvs/cv2.pdf" });
        await Context.SaveChangesAsync();
        // Xoá lỗi 1 file không được làm hỏng việc ẩn danh hoá
        _storage.DeleteFileAsync("/uploads/cvs/cv1.pdf", Arg.Any<CancellationToken>())
            .Returns<Task<bool>>(_ => throw new System.IO.IOException("đĩa bận"));

        var ok = await AnonHandler().Handle(new AnonymizeUserCommand(100), CancellationToken.None);

        ok.Should().BeTrue();
        foreach (var url in new[] { "/uploads/cvs/cv1.pdf", "/uploads/cvs/cv2.pdf", "/uploads/avatars/100/avatar.png", "/uploads/a.png" })
            await _storage.Received(1).DeleteFileAsync(url, Arg.Any<CancellationToken>());
        (await Context.CandidateCvs.IgnoreQueryFilters().Where(c => c.CandidateId == 100).Select(c => c.FileUrl).ToListAsync())
            .Should().OnlyContain(u => u == null, "bản ghi CV không còn trỏ tới file");
        (await Context.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == 100)).DeletedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Anonymize_AnhNgoaiHeThong_KhongGoiXoaFile()
    {
        var user = AddUser(100, CandidateRoleId);
        user.AvatarUrl = "https://lh3.googleusercontent.com/a/photo.jpg";
        await Context.SaveChangesAsync();

        await AnonHandler().Handle(new AnonymizeUserCommand(100), CancellationToken.None);

        await _storage.DidNotReceive().DeleteFileAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Anonymize_TaiKhoanKhongTonTai_TraVeFalse()
    {
        (await AnonHandler().Handle(new AnonymizeUserCommand(404), CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task Anonymize_XoaThongTinDinhDanhThuHoiTokenVaXoaPhien()
    {
        SeedCandidateData();

        var ok = await AnonHandler().Handle(new AnonymizeUserCommand(100), CancellationToken.None);

        ok.Should().BeTrue();
        var user = await Context.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == 100);
        user.FullName.Should().Be("Ẩn danh #100");
        user.Email.Should().MatchRegex(@"^anonymized_100_[0-9a-f]{6}@deleted\.local$");
        user.Username.Should().MatchRegex(@"^deleted_100_[0-9a-f]{6}$");
        user.Username.Length.Should().BeLessThanOrEqualTo(50, "cột username tối đa 50 ký tự");
        user.Email.Should().Contain(user.Username[^6..], "username và email dùng chung một hậu tố ngẫu nhiên");
        user.PhoneNumber.Should().BeEmpty();
        user.Phone.Should().BeNull();
        user.Address.Should().BeNull();
        user.AvatarUrl.Should().BeNull();
        user.GoogleId.Should().BeNull("không cho đăng nhập Google liên kết lại tài khoản đã xóa");
        user.EmailVerificationToken.Should().BeNull();
        user.EmailVerificationTokenExpiresAt.Should().BeNull();
        user.PasswordResetToken.Should().BeNull("link đặt lại mật khẩu còn hạn phải mất hiệu lực");
        user.PasswordResetTokenExpiresAt.Should().BeNull();
        user.IsActive.Should().BeFalse();
        user.DeletedAt.Should().NotBeNull();

        var candidate = await Context.Candidates.IgnoreQueryFilters().SingleAsync(c => c.Id == 100);
        candidate.FullName.Should().Be("Ẩn danh #100");
        candidate.BirthDate.Should().BeNull();
        candidate.Gender.Should().BeNull();
        candidate.VisibilityStatus.Should().Be(CandidateVisibilityStatus.PRIVATE, "hồ sơ đã xóa không được hiện khi NTD tìm ứng viên");
        candidate.Objective.Should().BeNull();
        candidate.ExperienceSummary.Should().BeNull();
        candidate.Skills.Should().BeNull();
        candidate.AvatarUrl.Should().BeNull();
        candidate.DeletedAt.Should().NotBeNull();

        (await Context.RefreshTokens.SingleAsync(t => t.UserId == 100)).IsRevoked.Should().BeTrue();
        (await Context.UserSessions.AnyAsync(s => s.UserId == 100)).Should().BeFalse();
    }

    [Fact]
    public async Task Anonymize_KhongConGiaTriCaNhanGocNaoTrongTaiKhoan()
    {
        // Lưới an toàn: quét mọi trường chuỗi của User và Candidate, không trường nào còn chứa dữ liệu gốc.
        SeedCandidateData();
        var original = await Context.Users.AsNoTracking().SingleAsync(u => u.Id == 100);
        var originalCandidate = await Context.Candidates.AsNoTracking().SingleAsync(c => c.Id == 100);
        var personalValues = new[]
        {
            original.Username, original.Email, original.PhoneNumber, original.Phone, original.FullName, original.Address,
            original.AvatarUrl, original.GoogleId, original.EmailVerificationToken, original.PasswordResetToken,
            originalCandidate.FullName, originalCandidate.AvatarUrl, originalCandidate.Objective,
            originalCandidate.ExperienceSummary, originalCandidate.Skills
        }.Where(v => !string.IsNullOrEmpty(v)).ToList();

        await AnonHandler().Handle(new AnonymizeUserCommand(100), CancellationToken.None);

        var user = await Context.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == 100);
        var candidate = await Context.Candidates.IgnoreQueryFilters().SingleAsync(c => c.Id == 100);
        var remaining = new object[] { user, candidate }
            .SelectMany(entity => entity.GetType().GetProperties()
                .Where(p => p.PropertyType == typeof(string) && p.Name != nameof(User.PasswordHash))
                .Select(p => (Field: $"{entity.GetType().Name}.{p.Name}", Value: (string?)p.GetValue(entity))))
            .Where(f => f.Value != null && personalValues.Contains(f.Value))
            .Select(f => f.Field);

        remaining.Should().BeEmpty("mọi dữ liệu định danh phải bị xóa hoặc thay thế");
    }

    [Fact]
    public async Task Anonymize_HaiLanAnDanh_UsernameVaEmailVanDuyNhat()
    {
        AddUser(100, CandidateRoleId);
        AddUser(101, CandidateRoleId);

        await AnonHandler().Handle(new AnonymizeUserCommand(100), CancellationToken.None);
        await AnonHandler().Handle(new AnonymizeUserCommand(101), CancellationToken.None);

        var users = await Context.Users.IgnoreQueryFilters().Where(u => u.Id == 100 || u.Id == 101).ToListAsync();
        users.Select(u => u.Username).Should().OnlyHaveUniqueItems();
        users.Select(u => u.Email).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Anonymize_SauKhiAnDanh_KhongConXuatDuocDuLieu()
    {
        SeedCandidateData();
        await AnonHandler().Handle(new AnonymizeUserCommand(100), CancellationToken.None);

        (await new ExportUserDataHandler(Context).Handle(new ExportUserDataQuery(100), CancellationToken.None)).Should().BeNull();
    }

    // ───────────── Validators ─────────────

    private static CreateUserCommand ValidCreate() =>
        new("newuser", "Secret@123", "Tên", "new@example.com", null, null, AccountType.User, 1, [], [CandidateRoleId]);

    [Fact]
    public void CreateValidator_DuLieuHopLe_KhongCoLoi()
    {
        new CreateUserValidator().Validate(ValidCreate()).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("ab", nameof(CreateUserCommand.Username))]
    [InlineData("", nameof(CreateUserCommand.Username))]
    public void CreateValidator_TenDangNhapQuaNgan_BaoLoi(string username, string field)
    {
        new CreateUserValidator().Validate(ValidCreate() with { Username = username })
            .Errors.Should().Contain(e => e.PropertyName == field);
    }

    [Theory]
    [InlineData("short1A")]      // < 8 ký tự
    [InlineData("alllower123")]  // thiếu chữ hoa
    [InlineData("ALLUPPER123")]  // thiếu chữ thường
    [InlineData("NoDigitsHere")] // thiếu chữ số
    public void CreateValidator_MatKhauYeu_BaoLoi(string password)
    {
        new CreateUserValidator().Validate(ValidCreate() with { Password = password })
            .Errors.Should().Contain(e => e.PropertyName == nameof(CreateUserCommand.Password));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("khong-phai-email")]
    public void CreateValidator_EmailKhongHopLe_BaoLoi(string? email)
    {
        new CreateUserValidator().Validate(ValidCreate() with { Email = email })
            .Errors.Should().Contain(e => e.PropertyName == nameof(CreateUserCommand.Email));
    }

    [Fact]
    public void CreateValidator_KhongChonVaiTro_BaoLoi()
    {
        new CreateUserValidator().Validate(ValidCreate() with { RoleIds = [] })
            .Errors.Should().ContainSingle(e => e.PropertyName == nameof(CreateUserCommand.RoleIds));
    }

    [Fact]
    public void UpdateValidator_IdEmailVaVaiTroKhongHopLe_BaoDuBaLoi()
    {
        var command = new UpdateUserCommand(0, null, "sai", null, null, AccountType.User, 1, [], true, null);

        new UpdateUserValidator().Validate(command).Errors.Select(e => e.PropertyName)
            .Should().BeEquivalentTo(nameof(UpdateUserCommand.Id), nameof(UpdateUserCommand.Email), nameof(UpdateUserCommand.RoleIds));
    }

    [Fact]
    public void ResetPasswordValidator_KiemTraIdVaDoManhMatKhau()
    {
        new ResetPasswordValidator().Validate(new ResetPasswordCommand(1, "NewPass@123")).IsValid.Should().BeTrue();
        new ResetPasswordValidator().Validate(new ResetPasswordCommand(0, "weak")).Errors.Select(e => e.PropertyName)
            .Should().Contain(nameof(ResetPasswordCommand.Id)).And.Contain(nameof(ResetPasswordCommand.NewPassword));
    }

    // ───────────── Bổ sung các ca còn thiếu (USER-UT-056 … 078) ─────────────

    // USER-UT-056 [BUG-USER-09]
    [Fact]
    public async Task GetUsers_PhamViOwnCaHaiQuyen_ChiThayChinhMinh()
    {
        SeedUsers();
        ActAs(userId: 101, minRoleLevel: 3);
        CurrentUser.GetDataScope("user-role:view").Returns(DataScope.OWN);
        CurrentUser.GetDataScope("user:view").Returns(DataScope.OWN);

        var result = await ListHandler().Handle(new GetUsersQuery(null), CancellationToken.None);

        result.Items.Should().ContainSingle().Which.Id.Should().Be(101);
    }

    // USER-UT-057
    [Fact]
    public async Task GetUsers_KhongTraVeTaiKhoanDaAnDanh()
    {
        SeedUsers();
        await AnonHandler().Handle(new AnonymizeUserCommand(101), CancellationToken.None);

        var result = await ListHandler().Handle(new GetUsersQuery(null), CancellationToken.None);

        result.Items.Select(u => u.Id).Should().BeEquivalentTo([100, 102]);
        result.Meta.Total.Should().Be(2);
    }

    // USER-UT-060
    [Fact]
    public async Task GetById_KhongTraVeMatKhauHayToken()
    {
        var user = AddUser(101, EmployerRoleId);
        user.PasswordHash = "$2a$11$bcrypt-hash-value";
        user.PasswordResetToken = "reset-token-xyz";
        user.EmailVerificationToken = "verify-token-abc";
        await Context.SaveChangesAsync();

        var dto = await new GetUserByIdQueryHandler(Context).Handle(new GetUserByIdQuery(101), CancellationToken.None);

        var properties = dto!.GetType().GetProperties();
        properties.Select(p => p.Name).Should().NotContain(n =>
            n.Contains("Hash", StringComparison.OrdinalIgnoreCase) || n.Contains("Token", StringComparison.OrdinalIgnoreCase));
        properties.Select(p => p.GetValue(dto) as string).Should()
            .NotContain(new[] { "$2a$11$bcrypt-hash-value", "reset-token-xyz", "verify-token-abc" });
    }

    // USER-UT-071 [BUG-USER-05]
    [Fact]
    public async Task Anonymize_XoaCachePhienDeAccessTokenBiTuChoiNgay()
    {
        AddUser(100, CandidateRoleId); // phiên "session-100"
        Context.UserSessions.Add(new UserSession { SessionId = "session-100-b", UserId = 100, RefreshToken = "rt-100-b", ExpiresAt = DateTime.Now.AddDays(1) });
        await Context.SaveChangesAsync();

        await AnonHandler().Handle(new AnonymizeUserCommand(100), CancellationToken.None);

        _sessionValidation.Received(1).InvalidateSessionCache("session-100");
        _sessionValidation.Received(1).InvalidateSessionCache("session-100-b");
        (await Context.UserSessions.AnyAsync(s => s.UserId == 100)).Should().BeFalse();
    }

    // USER-UT-072
    [Fact]
    public async Task Anonymize_TaiKhoanKhongPhaiUngVien_VanAnDanhUser()
    {
        AddUser(100, EmployerRoleId);

        var ok = await AnonHandler().Handle(new AnonymizeUserCommand(100), CancellationToken.None);

        ok.Should().BeTrue();
        var user = await Context.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == 100);
        user.FullName.Should().Be("Ẩn danh #100");
        user.Email.Should().EndWith("@deleted.local");
        user.IsActive.Should().BeFalse();
        user.DeletedAt.Should().NotBeNull();
        (await Context.Candidates.IgnoreQueryFilters().AnyAsync(c => c.Id == 100)).Should().BeFalse();
    }

    // USER-UT-078
    [Fact]
    public void CreateValidator_BienDoDai_TenDangNhap3KyTuMatKhau8Va50KyTuHopLe()
    {
        var validator = new CreateUserValidator();
        var password50 = "Aa1" + new string('x', 47);
        var password51 = "Aa1" + new string('x', 48);

        validator.Validate(ValidCreate() with { Username = "abc" }).IsValid.Should().BeTrue();
        validator.Validate(ValidCreate() with { Password = "Abcdef12" }).IsValid.Should().BeTrue();
        validator.Validate(ValidCreate() with { Password = password50 }).IsValid.Should().BeTrue();
        validator.Validate(ValidCreate() with { Password = password51 }).Errors
            .Should().ContainSingle(e => e.PropertyName == nameof(CreateUserCommand.Password));
    }
}
