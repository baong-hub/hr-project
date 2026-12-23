using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Companies.Commands.FollowCompany;
using HR.Application.Companies.Commands.UpdateCompany;
using HR.Application.Companies.Commands.VerifyCompany;
using HR.Application.Companies.Queries.GetCompanies;
using HR.Application.Companies.Queries.GetCompanyById;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace HR.UnitTests.Companies;

public class CompanyHandlersCoverageTests : IDisposable
{
    private const int EmployerUserId = 10;     // NTD công ty 1
    private const int CandidateUserId = 20;    // ứng viên

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public CompanyHandlersCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private static Company NewCompany(int id, string name, CompanyVerificationStatus status = CompanyVerificationStatus.DRAFT,
        string industry = "Khác", string? industryCode = null, string address = "", string? provinceCode = null,
        string? description = null, DateTime? createdAt = null) => new()
    {
        Id = id,
        Code = $"C{id}",
        Name = name,
        Industry = industry,
        IndustryCode = industryCode,
        SizeRange = "10-50",
        Address = address,
        AddressList = address,
        ProvinceCode = provinceCode,
        Description = description,
        VerificationStatus = status,
        TaxCode = "0100000000",
        CreatedAt = createdAt ?? new DateTime(2024, 1, id)
    };

    private async Task SeedBasicAsync()
    {
        _context.Companies.AddRange(NewCompany(1, "Công ty Một"), NewCompany(2, "Công ty Hai"));
        _context.Users.AddRange(
            new User { Id = EmployerUserId, Username = "emp", Email = "emp@test.com", PhoneNumber = "1" },
            new User { Id = CandidateUserId, Username = "cand", Email = "cand@test.com", PhoneNumber = "2" },
            new User { Id = 21, Username = "cand2", Email = "cand2@test.com", PhoneNumber = "3" });
        _context.Employers.Add(new Employer { Id = 100, UserId = EmployerUserId, CompanyId = 1, RoleInCompany = RoleInCompany.OWNER });
        _context.Candidates.AddRange(
            new Candidate { Id = CandidateUserId, FullName = "Ứng viên" },
            new Candidate { Id = 21, FullName = "Ứng viên 2" });
        await _context.SaveChangesAsync();
    }

    private void LoginAs(int userId, bool isAdmin = false)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(isAdmin);
    }

    // ===== VerifyCompany =====

    private VerifyCompanyCommandHandler VerifyHandler => new(_context, _currentUser);

    [Fact]
    public async Task VerifyCompany_CongTyKhongTonTai_NemNotFound()
    {
        LoginAs(1, isAdmin: true);

        var act = () => VerifyHandler.Handle(new VerifyCompanyCommand(999, "VERIFY"), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("COMPANY_NOT_FOUND");
    }

    [Theory]
    [InlineData("REQUEST_VERIFICATION")]
    [InlineData(" request ")]
    public async Task VerifyCompany_NtdGuiYeuCauChoCongTyMinh_ChuyenChoDuyetVaCapNhatMaSoThue(string action)
    {
        await SeedBasicAsync();
        LoginAs(EmployerUserId);

        var dto = await VerifyHandler.Handle(new VerifyCompanyCommand(1, action, "  0312345678  "), CancellationToken.None);

        dto.VerificationStatus.Should().Be("PENDING_VERIFICATION");
        dto.TaxCode.Should().Be("0312345678");
        dto.IsVerified.Should().BeFalse();
        dto.IsFollowing.Should().BeFalse();
        var company = await _context.Companies.FindAsync(1);
        company!.VerificationStatus.Should().Be(CompanyVerificationStatus.PENDING_VERIFICATION);
        company.TaxCode.Should().Be("0312345678");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task VerifyCompany_GuiYeuCauKhongKemMaSoThue_GiuMaSoThueCu(string? taxCode)
    {
        await SeedBasicAsync();
        LoginAs(EmployerUserId);

        var dto = await VerifyHandler.Handle(new VerifyCompanyCommand(1, "REQUEST", taxCode), CancellationToken.None);

        dto.TaxCode.Should().Be("0100000000");
        dto.VerificationStatus.Should().Be("PENDING_VERIFICATION");
    }

    [Theory]
    [InlineData("VERIFY")]
    [InlineData("APPROVE")]
    [InlineData("REJECT")]
    public async Task VerifyCompany_NtdTuDuyetHoacTuChoi_NemForbidden(string action)
    {
        // NTD không được tự duyệt / từ chối, kể cả với công ty của mình
        await SeedBasicAsync();
        LoginAs(EmployerUserId);

        var act = () => VerifyHandler.Handle(new VerifyCompanyCommand(1, action), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("COMPANY_VERIFY_FORBIDDEN");
        (await _context.Companies.FindAsync(1))!.VerificationStatus.Should().Be(CompanyVerificationStatus.DRAFT);
    }

    [Fact]
    public async Task VerifyCompany_NtdGuiYeuCauChoCongTyKhac_NemForbiddenVaKhongDoiMaSoThue()
    {
        await SeedBasicAsync();
        LoginAs(EmployerUserId);

        var act = () => VerifyHandler.Handle(new VerifyCompanyCommand(2, "REQUEST", "999"), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        var other = await _context.Companies.FindAsync(2);
        other!.TaxCode.Should().Be("0100000000");
        other.VerificationStatus.Should().Be(CompanyVerificationStatus.DRAFT);
    }

    [Theory]
    [InlineData("verify")]
    [InlineData("APPROVE")]
    public async Task VerifyCompany_AdminDuyet_DanhDauDaXacMinh(string action)
    {
        await SeedBasicAsync();
        _context.CandidateFollows.Add(new CandidateFollow { CandidateId = CandidateUserId, CompanyId = 2, FollowedAt = DateTime.Now });
        await _context.SaveChangesAsync();
        LoginAs(1, isAdmin: true);

        var dto = await VerifyHandler.Handle(new VerifyCompanyCommand(2, action), CancellationToken.None);

        dto.Id.Should().Be(2);
        dto.Name.Should().Be("Công ty Hai");
        dto.VerificationStatus.Should().Be("VERIFIED");
        dto.IsVerified.Should().BeTrue();
        dto.FollowersCount.Should().Be(1);
        (await _context.Companies.FindAsync(2))!.IsVerified.Should().BeTrue();
    }

    [Fact]
    public async Task VerifyCompany_AdminTuChoi_BoDanhDauXacMinh()
    {
        await SeedBasicAsync();
        var company = await _context.Companies.FindAsync(2);
        company!.IsVerified = true;
        company.VerificationStatus = CompanyVerificationStatus.VERIFIED;
        await _context.SaveChangesAsync();
        LoginAs(1, isAdmin: true);

        var dto = await VerifyHandler.Handle(new VerifyCompanyCommand(2, "REJECT"), CancellationToken.None);

        dto.VerificationStatus.Should().Be("REJECTED");
        dto.IsVerified.Should().BeFalse();
        company.IsVerified.Should().BeFalse();
    }

    // ===== GetCompanyById =====

    [Fact]
    public async Task GetCompanyById_KhongTonTai_NemNotFound()
    {
        LoginAs(0);

        var act = () => new GetCompanyByIdHandler(_context, _currentUser).Handle(new GetCompanyByIdQuery(5), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("COMPANY_NOT_FOUND");
    }

    [Fact]
    public async Task GetCompanyById_KhachChuaDangNhap_IsFollowingNullVaAnhXaDayDu()
    {
        var company = NewCompany(1, "Công ty Một", CompanyVerificationStatus.VERIFIED, industry: "IT", address: "Hà Nội", description: "Mô tả");
        company.LogoUrl = "logo.png";
        company.BannerUrl = "banner.png";
        company.Website = "https://c1.vn";
        company.FoundedYear = 2010;
        company.Benefits = "B";
        company.Contact = "C";
        company.SocialLinks = "S";
        company.VideoUrl = "V";
        company.OfficeGallery = "G";
        company.CultureHighlights = "H";
        company.CompanyFaqs = "F";
        company.Testimonials = "T";
        _context.Companies.Add(company);
        _context.Candidates.Add(new Candidate { Id = CandidateUserId, FullName = "UV" });
        _context.CandidateFollows.Add(new CandidateFollow { CandidateId = CandidateUserId, CompanyId = 1, FollowedAt = DateTime.Now });
        await _context.SaveChangesAsync();
        LoginAs(0);

        var dto = await new GetCompanyByIdHandler(_context, _currentUser).Handle(new GetCompanyByIdQuery(1), CancellationToken.None);

        dto.IsFollowing.Should().BeNull();
        dto.FollowersCount.Should().Be(1);
        dto.IsVerified.Should().BeTrue(); // trạng thái VERIFIED dù cờ IsVerified = false
        dto.Should().BeEquivalentTo(new
        {
            Id = 1, Name = "Công ty Một", LogoUrl = "logo.png", BannerUrl = "banner.png", TaxCode = "0100000000",
            Website = "https://c1.vn", Industry = "IT", SizeRange = "10-50", FoundedYear = (int?)2010, Address = "Hà Nội",
            Description = "Mô tả", Benefits = "B", Contact = "C", SocialLinks = "S", VerificationStatus = "VERIFIED",
            VideoUrl = "V", OfficeGallery = "G", CultureHighlights = "H", CompanyFaqs = "F", Testimonials = "T"
        });
    }

    [Theory]
    [InlineData(CandidateUserId, true)]
    [InlineData(21, false)]
    public async Task GetCompanyById_DaDangNhap_TraVeTrangThaiTheoDoiCuaChinhNguoiDung(int userId, bool expected)
    {
        await SeedBasicAsync();
        _context.CandidateFollows.Add(new CandidateFollow { CandidateId = CandidateUserId, CompanyId = 1, FollowedAt = DateTime.Now });
        await _context.SaveChangesAsync();
        LoginAs(userId);

        var dto = await new GetCompanyByIdHandler(_context, _currentUser).Handle(new GetCompanyByIdQuery(1), CancellationToken.None);

        dto.IsFollowing.Should().Be(expected);
        dto.IsVerified.Should().BeFalse();
    }

    // ===== FollowCompany =====

    // COMP-UT-025 [BUG-COMP-01]
    [Fact]
    public async Task VerifyCompany_CongTyDaXacMinhGuiYeuCauMaSoThueMoi_BoDanhDauXacMinh()
    {
        await SeedBasicAsync();
        var company = await _context.Companies.FindAsync(1);
        company!.VerificationStatus = CompanyVerificationStatus.VERIFIED;
        company.IsVerified = true;
        await _context.SaveChangesAsync();
        LoginAs(EmployerUserId);

        var dto = await VerifyHandler.Handle(new VerifyCompanyCommand(1, "REQUEST", "0399999999"), CancellationToken.None);

        dto.VerificationStatus.Should().Be("PENDING_VERIFICATION");
        dto.IsVerified.Should().BeFalse("MST mới chưa được duyệt thì không hiển thị 'Đã xác minh'");
        var saved = await _context.Companies.AsNoTracking().SingleAsync(c => c.Id == 1);
        saved.IsVerified.Should().BeFalse();
        saved.TaxCode.Should().Be("0399999999");
    }

    // COMP-UT-026 [BUG-COMP-02]
    [Theory]
    [InlineData("FOO")]
    [InlineData("")]
    public async Task VerifyCompany_AdminGuiActionKhongHopLe_NemBadRequestVaKhongLuu(string action)
    {
        await SeedBasicAsync();
        LoginAs(1, isAdmin: true);

        var act = () => VerifyHandler.Handle(new VerifyCompanyCommand(1, action), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("COMPANY_VERIFY_INVALID_ACTION");
        var saved = await _context.Companies.AsNoTracking().SingleAsync(c => c.Id == 1);
        saved.VerificationStatus.Should().Be(CompanyVerificationStatus.DRAFT);
        saved.IsVerified.Should().BeFalse();
    }

    private FollowCompanyHandler FollowHandler => new(_context, _currentUser);

    [Fact]
    public async Task FollowCompany_ChuaDangNhap_NemForbidden()
    {
        LoginAs(0);

        var act = () => FollowHandler.Handle(new FollowCompanyCommand(1), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("UNAUTHORIZED");
    }

    [Fact]
    public async Task FollowCompany_CongTyKhongTonTai_NemNotFound()
    {
        await SeedBasicAsync();
        LoginAs(CandidateUserId);

        var act = () => FollowHandler.Handle(new FollowCompanyCommand(999), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task FollowCompany_KhongPhaiUngVien_NemForbidden()
    {
        await SeedBasicAsync();
        LoginAs(EmployerUserId);

        var act = () => FollowHandler.Handle(new FollowCompanyCommand(1), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("FOLLOW_CANDIDATE_ONLY");
        (await _context.CandidateFollows.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task FollowCompany_GoiHaiLan_TheoDoiRoiBoTheoDoi()
    {
        await SeedBasicAsync();
        _context.CandidateFollows.Add(new CandidateFollow { CandidateId = 21, CompanyId = 1, FollowedAt = DateTime.Now });
        await _context.SaveChangesAsync();
        LoginAs(CandidateUserId);

        var first = await FollowHandler.Handle(new FollowCompanyCommand(1), CancellationToken.None);
        first.Should().Be(new HR.Application.Companies.Dtos.FollowResultDto(1, true, 2));

        var second = await FollowHandler.Handle(new FollowCompanyCommand(1), CancellationToken.None);
        second.Should().Be(new HR.Application.Companies.Dtos.FollowResultDto(1, false, 1));
        (await _context.CandidateFollows.AnyAsync(f => f.CandidateId == CandidateUserId)).Should().BeFalse();
    }

    // ===== UpdateCompany =====

    private static UpdateCompanyCommand UpdateCommand(int id) => new(
        id, "Tên mới", "logo.png", "banner.png", "Mô tả mới", "https://new.vn", "50-100", "Tài chính", "Đà Nẵng");

    [Fact]
    public async Task UpdateCompany_ChuaDangNhap_NemForbidden()
    {
        LoginAs(0);

        var act = () => new UpdateCompanyHandler(_context, _currentUser).Handle(UpdateCommand(1), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("UNAUTHORIZED");
    }

    [Fact]
    public async Task UpdateCompany_CongTyKhongTonTai_NemNotFound()
    {
        await SeedBasicAsync();
        LoginAs(EmployerUserId);

        var act = () => new UpdateCompanyHandler(_context, _currentUser).Handle(UpdateCommand(999), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task UpdateCompany_KhongPhaiNhaTuyenDung_NemForbidden()
    {
        await SeedBasicAsync();
        LoginAs(CandidateUserId);

        var act = () => new UpdateCompanyHandler(_context, _currentUser).Handle(UpdateCommand(1), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("COMPANY_FORBIDDEN_UPDATE");
        (await _context.Companies.FindAsync(1))!.Name.Should().Be("Công ty Một");
    }

    [Fact]
    public async Task UpdateCompany_AdminCapNhatDayDuTruongTuyChon_GhiNhanTatCa()
    {
        await SeedBasicAsync();
        LoginAs(1, isAdmin: true);
        var command = UpdateCommand(2) with
        {
            Benefits = "Thưởng", VideoUrl = "video", OfficeGallery = "gallery", CultureHighlights = "culture",
            CompanyFaqs = "faqs", Testimonials = "testi", SocialLinks = "social", Contact = "contact"
        };

        var dto = await new UpdateCompanyHandler(_context, _currentUser).Handle(command, CancellationToken.None);

        dto.IsFollowing.Should().BeFalse();
        var company = await _context.Companies.FindAsync(2);
        company!.Should().BeEquivalentTo(new
        {
            Name = "Tên mới", LogoUrl = "logo.png", BannerUrl = "banner.png", Description = "Mô tả mới", Website = "https://new.vn",
            SizeRange = "50-100", Industry = "Tài chính", Address = "Đà Nẵng", Benefits = "Thưởng", VideoUrl = "video",
            OfficeGallery = "gallery", CultureHighlights = "culture", CompanyFaqs = "faqs", Testimonials = "testi",
            SocialLinks = "social", Contact = "contact"
        });
        dto.Contact.Should().Be("contact");
        dto.Testimonials.Should().Be("testi");
    }

    [Fact]
    public async Task UpdateCompany_TruongTuyChonNull_GiuGiaTriCu()
    {
        await SeedBasicAsync();
        var company = await _context.Companies.FindAsync(1);
        company!.Benefits = "Cũ";
        company.Contact = "Liên hệ cũ";
        await _context.SaveChangesAsync();
        LoginAs(EmployerUserId);

        var dto = await new UpdateCompanyHandler(_context, _currentUser).Handle(UpdateCommand(1), CancellationToken.None);

        dto.Name.Should().Be("Tên mới");
        dto.Benefits.Should().Be("Cũ");
        dto.Contact.Should().Be("Liên hệ cũ");
    }

    // ===== GetCompanies =====

    private GetCompaniesHandler CompaniesHandler => new(_context, _currentUser);

    [Fact]
    public async Task GetCompanies_KhongLoc_BoQuaCongTyBiTuChoiHoacDinhChiVaSapXepMoiNhat()
    {
        _context.Companies.AddRange(
            NewCompany(1, "A", createdAt: new DateTime(2024, 1, 1)),
            NewCompany(2, "B", CompanyVerificationStatus.VERIFIED, createdAt: new DateTime(2024, 3, 1)),
            NewCompany(3, "C", CompanyVerificationStatus.REJECTED),
            NewCompany(4, "D", CompanyVerificationStatus.SUSPENDED),
            NewCompany(5, "E", CompanyVerificationStatus.PENDING_VERIFICATION, createdAt: new DateTime(2024, 2, 1)));
        await _context.SaveChangesAsync();
        LoginAs(0);

        var result = await CompaniesHandler.Handle(new GetCompaniesQuery(), CancellationToken.None);

        result.Items.Select(c => c.Id).Should().Equal(2, 5, 1);
        result.Items.Should().OnlyContain(c => c.IsFollowing == null);
        result.Items[0].IsVerified.Should().BeTrue();
        result.Meta.Total.Should().Be(3);
    }

    [Theory]
    [InlineData(0, 0, 1, 1)]      // trang / kích thước không hợp lệ -> 1
    [InlineData(-3, 500, 1, 100)] // kích thước tối đa 100
    public async Task GetCompanies_ThamSoPhanTrangNgoaiKhoang_DuocChuanHoa(int page, int pageSize, int expectedPage, int expectedSize)
    {
        _context.Companies.AddRange(NewCompany(1, "A"), NewCompany(2, "B"));
        await _context.SaveChangesAsync();
        LoginAs(0);

        var result = await CompaniesHandler.Handle(new GetCompaniesQuery(page, pageSize), CancellationToken.None);

        result.Meta.Page.Should().Be(expectedPage);
        result.Meta.PageSize.Should().Be(expectedSize);
        result.Items.Should().HaveCount(Math.Min(2, expectedSize));
    }

    [Fact]
    public async Task GetCompanies_TimKiemTheoTenHoacMoTa_KhongPhanBietHoaThuong()
    {
        _context.Companies.AddRange(
            NewCompany(1, "FPT Software"),
            NewCompany(2, "Khác", description: "Đối tác của fpt"),
            NewCompany(3, "Viettel"));
        await _context.SaveChangesAsync();
        LoginAs(0);

        var result = await CompaniesHandler.Handle(new GetCompaniesQuery(Search: "  FPT "), CancellationToken.None);

        result.Items.Select(c => c.Id).Should().BeEquivalentTo([1, 2]);
    }

    [Fact]
    public async Task GetCompanies_DaDangNhap_TraVeSoNguoiTheoDoiVaTrangThaiTheoDoi()
    {
        await SeedBasicAsync();
        _context.CandidateFollows.AddRange(
            new CandidateFollow { CandidateId = CandidateUserId, CompanyId = 1, FollowedAt = DateTime.Now },
            new CandidateFollow { CandidateId = 21, CompanyId = 1, FollowedAt = DateTime.Now },
            new CandidateFollow { CandidateId = 21, CompanyId = 2, FollowedAt = DateTime.Now });
        await _context.SaveChangesAsync();
        LoginAs(CandidateUserId);

        var result = await CompaniesHandler.Handle(new GetCompaniesQuery(), CancellationToken.None);

        var c1 = result.Items.Single(c => c.Id == 1);
        c1.FollowersCount.Should().Be(2);
        c1.IsFollowing.Should().BeTrue();
        var c2 = result.Items.Single(c => c.Id == 2);
        c2.FollowersCount.Should().Be(1);
        c2.IsFollowing.Should().BeFalse();
    }

    private async Task SeedFilterCompaniesAsync()
    {
        _context.Companies.AddRange(
            NewCompany(1, "IT Hà Nội", industryCode: "cong-nghe-thong-tin", address: "Cầu Giấy, Hà Nội", createdAt: new DateTime(2024, 1, 1)),
            NewCompany(2, "IT HCM", industryCode: "cong-nghe-thong-tin", address: "Quận 1", provinceCode: "ho-chi-minh", createdAt: new DateTime(2024, 2, 1)),
            NewCompany(3, "IT Hà Nội 2", industry: "IT", industryCode: "IT", address: "", provinceCode: "HN", createdAt: new DateTime(2024, 3, 1)),
            NewCompany(4, "Ngân hàng HN", industryCode: "ngan-hang-tai-chinh", address: "Hà Nội", createdAt: new DateTime(2024, 4, 1)),
            NewCompany(5, "Bị từ chối", CompanyVerificationStatus.REJECTED, industryCode: "cong-nghe-thong-tin", address: "Hà Nội"),
            NewCompany(6, "Ngành lạ", industry: "Nuôi trồng Thủy Sản Đặc Biệt", address: "Hà Nội", createdAt: new DateTime(2024, 5, 1)));
        await _context.SaveChangesAsync();
    }

    [Fact]
    public async Task GetCompanies_LocTheoMaNganh_ChiTraVeCongTyCuaNganh()
    {
        await SeedFilterCompaniesAsync();
        LoginAs(0);

        var result = await CompaniesHandler.Handle(new GetCompaniesQuery(Industry: "cong-nghe-thong-tin"), CancellationToken.None);

        // Giữ thứ tự mới nhất trước, bỏ công ty bị từ chối
        result.Items.Select(c => c.Id).Should().Equal(3, 2, 1);
        result.Meta.Total.Should().Be(3);
    }

    [Fact]
    public async Task GetCompanies_LocTheoNganhVaTinh_KetHopCaHaiDieuKien()
    {
        await SeedFilterCompaniesAsync();
        LoginAs(0);

        var result = await CompaniesHandler.Handle(new GetCompaniesQuery(Industry: "IT", Province: "ha-noi"), CancellationToken.None);

        // Công ty 3 khớp nhờ mã tỉnh cũ "HN", công ty 1 khớp nhờ địa chỉ
        result.Items.Select(c => c.Id).Should().Equal(3, 1);
    }

    [Fact]
    public async Task GetCompanies_LocTheoTinhVaPhanTrang_TongSoTheoKetQuaLoc()
    {
        await SeedFilterCompaniesAsync();
        LoginAs(0);

        var page1 = await CompaniesHandler.Handle(new GetCompaniesQuery(1, 2, Province: "Hà Nội"), CancellationToken.None);
        var page2 = await CompaniesHandler.Handle(new GetCompaniesQuery(2, 2, Province: "Hà Nội"), CancellationToken.None);

        page1.Meta.Total.Should().Be(4);
        page1.Items.Select(c => c.Id).Should().Equal(6, 4);
        page2.Items.Select(c => c.Id).Should().Equal(3, 1);
    }

    [Fact]
    public async Task GetCompanies_NganhKhongCoTrongDanhMuc_SoKhopTheoVanBan()
    {
        await SeedFilterCompaniesAsync();
        LoginAs(0);

        var result = await CompaniesHandler.Handle(new GetCompaniesQuery(Industry: "thuy san dac biet"), CancellationToken.None);

        result.Items.Select(c => c.Id).Should().Equal(6);
    }

    [Fact]
    public async Task GetCompanies_TinhKhongNhanDien_TraVeRong()
    {
        await SeedFilterCompaniesAsync();
        LoginAs(0);

        var result = await CompaniesHandler.Handle(new GetCompaniesQuery(Province: "Atlantis"), CancellationToken.None);

        result.Items.Should().BeEmpty();
        result.Meta.Total.Should().Be(0);
    }

    // ===== Cờ IsVerified (dữ liệu cũ: đã đánh dấu xác minh nhưng trạng thái chưa là VERIFIED) =====

    private async Task SeedLegacyVerifiedCompanyAsync()
    {
        await SeedBasicAsync();
        var company = await _context.Companies.FindAsync(1);
        company!.IsVerified = true;
        company.VerificationStatus = CompanyVerificationStatus.PENDING_VERIFICATION;
        await _context.SaveChangesAsync();
    }

    [Fact]
    public async Task GetCompanyById_CoCoIsVerified_TraVeDaXacMinh()
    {
        await SeedLegacyVerifiedCompanyAsync();
        LoginAs(0);

        var dto = await new GetCompanyByIdHandler(_context, _currentUser).Handle(new GetCompanyByIdQuery(1), CancellationToken.None);

        dto.IsVerified.Should().BeTrue();
        dto.VerificationStatus.Should().Be("PENDING_VERIFICATION");
    }

    [Fact]
    public async Task GetCompanies_CoCoIsVerified_TraVeDaXacMinh()
    {
        await SeedLegacyVerifiedCompanyAsync();
        LoginAs(0);

        var result = await CompaniesHandler.Handle(new GetCompaniesQuery(), CancellationToken.None);

        result.Items.Single(c => c.Id == 1).IsVerified.Should().BeTrue();
        result.Items.Single(c => c.Id == 2).IsVerified.Should().BeFalse();
    }

    [Fact]
    public async Task UpdateCompany_CongTyDaXacMinh_GiuDanhDauXacMinh()
    {
        await SeedLegacyVerifiedCompanyAsync();
        LoginAs(EmployerUserId);

        var dto = await new UpdateCompanyHandler(_context, _currentUser).Handle(UpdateCommand(1), CancellationToken.None);

        dto.IsVerified.Should().BeTrue();
    }

    // COMP-UT-009
    [Fact]
    public async Task UpdateCompany_DaDangNhapLaUngVienTheoDoi_TraIsFollowingVaSoNguoiTheoDoi()
    {
        await SeedBasicAsync();
        _context.CandidateFollows.AddRange(
            new CandidateFollow { CandidateId = CandidateUserId, CompanyId = 2, FollowedAt = DateTime.Now },
            new CandidateFollow { CandidateId = 21, CompanyId = 2, FollowedAt = DateTime.Now });
        await _context.SaveChangesAsync();
        LoginAs(CandidateUserId, isAdmin: true); // Admin có user id trùng một lượt theo dõi

        var dto = await new UpdateCompanyHandler(_context, _currentUser).Handle(UpdateCommand(2), CancellationToken.None);

        dto.FollowersCount.Should().Be(2);
        dto.IsFollowing.Should().BeTrue();
    }

    // COMP-UT-027
    [Fact]
    public async Task VerifyCompany_NtdGuiActionKhongHopLe_NemForbidden()
    {
        await SeedBasicAsync();
        LoginAs(EmployerUserId);

        var act = () => VerifyHandler.Handle(new VerifyCompanyCommand(1, "FOO"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("COMPANY_VERIFY_FORBIDDEN");
        (await _context.Companies.FindAsync(1))!.VerificationStatus.Should().Be(CompanyVerificationStatus.DRAFT);
    }

    // COMP-UT-028
    [Fact]
    public async Task VerifyCompany_AdminGuiYeuCauThayNtd_ChuyenChoDuyet()
    {
        await SeedBasicAsync();
        LoginAs(1, isAdmin: true); // Admin không thuộc công ty nào

        var dto = await VerifyHandler.Handle(new VerifyCompanyCommand(2, "REQUEST"), CancellationToken.None);

        dto.VerificationStatus.Should().Be("PENDING_VERIFICATION");
        (await _context.Companies.FindAsync(2))!.VerificationStatus.Should().Be(CompanyVerificationStatus.PENDING_VERIFICATION);
    }

    // COMP-UT-029
    [Fact]
    public async Task VerifyCompany_TraVeSoNguoiTheoDoiVaIsFollowingFalse()
    {
        await SeedBasicAsync();
        _context.Candidates.Add(new Candidate { Id = 22, FullName = "Ứng viên 3" });
        _context.CandidateFollows.AddRange(
            new CandidateFollow { CandidateId = CandidateUserId, CompanyId = 2, FollowedAt = DateTime.Now },
            new CandidateFollow { CandidateId = 21, CompanyId = 2, FollowedAt = DateTime.Now },
            new CandidateFollow { CandidateId = 22, CompanyId = 2, FollowedAt = DateTime.Now });
        await _context.SaveChangesAsync();
        LoginAs(CandidateUserId, isAdmin: true);

        var dto = await VerifyHandler.Handle(new VerifyCompanyCommand(2, "APPROVE"), CancellationToken.None);

        dto.FollowersCount.Should().Be(3);
        dto.IsFollowing.Should().BeFalse();
    }

    // COMP-UT-034
    [Fact]
    public async Task FollowCompany_CongTyCoNguoiKhacTheoDoi_DemTongSoNguoiTheoDoi()
    {
        await SeedBasicAsync();
        _context.Candidates.Add(new Candidate { Id = 22, FullName = "Ứng viên 3" });
        _context.CandidateFollows.AddRange(
            new CandidateFollow { CandidateId = 21, CompanyId = 1, FollowedAt = DateTime.Now },
            new CandidateFollow { CandidateId = 22, CompanyId = 1, FollowedAt = DateTime.Now });
        await _context.SaveChangesAsync();
        LoginAs(CandidateUserId);

        var result = await FollowHandler.Handle(new FollowCompanyCommand(1), CancellationToken.None);

        result.IsFollowing.Should().BeTrue();
        result.FollowersCount.Should().Be(3);
        (await _context.CandidateFollows.Where(f => f.CompanyId == 1).Select(f => f.CandidateId).ToListAsync())
            .Should().BeEquivalentTo(new[] { 21, 22, CandidateUserId });
    }

    // COMP-UT-046
    [Fact]
    public async Task GetCompanies_LocTheoTrangVuotTongSo_TraVeRongVaGiuTongSo()
    {
        await SeedFilterCompaniesAsync();
        LoginAs(0);

        var result = await CompaniesHandler.Handle(new GetCompaniesQuery(Page: 99, Industry: "cong-nghe-thong-tin"), CancellationToken.None);

        result.Items.Should().BeEmpty();
        result.Meta.Total.Should().Be(3);
        result.Meta.Page.Should().Be(99);
    }
}
