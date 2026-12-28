using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Cvs.Queries.GetCandidateCvs;
using HR.Application.Cvs.Queries.GetCandidateProfile;
using HR.Application.Cvs.Queries.SearchCandidates;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Cvs;

public class CvQueriesCoverageTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public CvQueriesCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void LoginAs(int userId, bool isAdmin = false)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(isAdmin);
    }

    private static User NewUser(int id, string? fullName = null, string? address = null, string? avatar = null) =>
        new() { Id = id, Username = $"u{id}", Email = $"u{id}@test.com", FullName = fullName, Address = address, AvatarUrl = avatar, PhoneNumber = $"09{id:D8}" };

    // ===== GetCandidateCvs =====

    [Fact]
    public async Task GetCandidateCvs_ChuaDangNhap_NemForbidden()
    {
        LoginAs(0);

        var act = () => new GetCandidateCvsHandler(_context, _currentUser, Substitute.For<IStorageService>()).Handle(new GetCandidateCvsQuery(), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("UNAUTHORIZED");
    }

    [Fact]
    public async Task GetCandidateCvs_ChuaCoHoSoUngVien_TraVeRong()
    {
        LoginAs(5);

        var result = await new GetCandidateCvsHandler(_context, _currentUser, Substitute.For<IStorageService>()).Handle(new GetCandidateCvsQuery(), CancellationToken.None);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetCandidateCvs_CoNhieuCv_ChiTraCvCuaMinhMacDinhTruocRoiMoiNhat()
    {
        _context.Candidates.AddRange(new Candidate { Id = 1, FullName = "A" }, new Candidate { Id = 2, FullName = "B" });
        _context.CandidateCvs.AddRange(
            new CandidateCv { Id = 11, CandidateId = 1, CvTitle = "Cũ", CreatedAt = new DateTime(2024, 1, 1), FileUrl = "/a.pdf", FileSizeBytes = 100 },
            new CandidateCv { Id = 12, CandidateId = 1, CvTitle = "Mới", CreatedAt = new DateTime(2024, 6, 1) },
            new CandidateCv { Id = 13, CandidateId = 1, CvTitle = "Mặc định", CreatedAt = new DateTime(2023, 1, 1), IsDefault = true, CvType = CvType.BUILDER },
            new CandidateCv { Id = 21, CandidateId = 2, CvTitle = "Của B", CreatedAt = new DateTime(2025, 1, 1) });
        await _context.SaveChangesAsync();
        LoginAs(1);

        var result = await new GetCandidateCvsHandler(_context, _currentUser, Substitute.For<IStorageService>()).Handle(new GetCandidateCvsQuery(), CancellationToken.None);

        result.Select(c => c.Id).Should().Equal(13, 12, 11);
        result[0].CvType.Should().Be("BUILDER");
        result[0].IsDefault.Should().BeTrue();
        var old = result[2];
        old.Should().BeEquivalentTo(new { CandidateId = 1, CvTitle = "Cũ", FileUrl = "/a.pdf", FileSizeBytes = (long?)100, CvType = "UPLOAD" });
        old.CreatedAt.Should().Be(new DateTime(2024, 1, 1));
        old.UpdatedAt.Should().NotBe(default);
    }

    // ===== GetMyCandidateProfile =====

    private GetMyCandidateProfileHandler ProfileHandler => new(_context, _currentUser);

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task GetMyCandidateProfile_ChuaDangNhap_TraVeNull(int userId)
    {
        LoginAs(userId);

        (await ProfileHandler.Handle(new GetMyCandidateProfileQuery(), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task GetMyCandidateProfile_UserKhongTonTai_TraVeNull()
    {
        LoginAs(42);

        (await ProfileHandler.Handle(new GetMyCandidateProfileQuery(), CancellationToken.None)).Should().BeNull();
    }

    [Theory]
    [InlineData("Trần B", "Trần B")]
    [InlineData(null, "Ứng viên")]
    public async Task GetMyCandidateProfile_ChuaCoHoSoUngVien_TraVeHoSoTrongTuTaiKhoan(string? fullName, string expectedName)
    {
        _context.Users.Add(NewUser(4, fullName, avatar: "/a.png"));
        await _context.SaveChangesAsync();
        LoginAs(4);

        var dto = await ProfileHandler.Handle(new GetMyCandidateProfileQuery(), CancellationToken.None);

        dto.Should().NotBeNull();
        dto!.Id.Should().Be(4);
        dto.FullName.Should().Be(expectedName);
        dto.AvatarUrl.Should().Be("/a.png");
        dto.Objective.Should().BeEmpty();
        dto.Skills.Should().BeEmpty();
        dto.VisibilityStatus.Should().Be("PRIVATE");
    }

    [Fact]
    public async Task GetMyCandidateProfile_CoHoSo_TraVeThongTinVaKyNangKhongTrung()
    {
        _context.Users.AddRange(NewUser(1, "Tên tài khoản", avatar: "/user.png"), NewUser(2, "Người khác"));
        _context.Candidates.AddRange(
            new Candidate
            {
                Id = 1, FullName = "Nguyễn A", AvatarUrl = "/cand.png", Gender = Gender.MALE, BirthDate = new DateTime(1995, 5, 1),
                Objective = "Backend", VisibilityStatus = CandidateVisibilityStatus.PUBLIC
            },
            new Candidate { Id = 2, FullName = "B" });
        _context.Skills.AddRange(new Skill { Id = 5, SkillName = "C#" }, new Skill { Id = 6, SkillName = "SQL" });
        _context.CandidateSkills.AddRange(
            new CandidateSkill { CandidateId = 1, SkillId = 5 },
            new CandidateSkill { CandidateId = 1, SkillId = 6 },
            new CandidateSkill { CandidateId = 2, SkillId = 5 });
        await _context.SaveChangesAsync();
        LoginAs(1);

        var dto = await ProfileHandler.Handle(new GetMyCandidateProfileQuery(), CancellationToken.None);

        dto!.Should().BeEquivalentTo(new
        {
            Id = 1, FullName = "Nguyễn A", AvatarUrl = "/cand.png", Gender = "MALE", BirthDate = (DateTime?)new DateTime(1995, 5, 1),
            Objective = "Backend", VisibilityStatus = "PUBLIC"
        });
        dto.Skills.Should().BeEquivalentTo(["C#", "SQL"]);
    }

    [Theory]
    [InlineData("Tên tài khoản", "Tên tài khoản")]
    [InlineData(null, "Ứng viên")]
    public async Task GetMyCandidateProfile_HoSoKhongCoTenVaAnh_LayTuTaiKhoan(string? userFullName, string expectedName)
    {
        _context.Users.Add(NewUser(1, userFullName, avatar: "/user.png"));
        _context.Candidates.Add(new Candidate { Id = 1, FullName = "  " });
        await _context.SaveChangesAsync();
        LoginAs(1);

        var dto = await ProfileHandler.Handle(new GetMyCandidateProfileQuery(), CancellationToken.None);

        dto!.FullName.Should().Be(expectedName);
        dto.AvatarUrl.Should().Be("/user.png");
        dto.Gender.Should().BeNull();
        dto.Skills.Should().BeEmpty();
    }

    // ===== SearchCandidates =====

    private SearchCandidatesHandler SearchHandler => new(_context, _currentUser, Substitute.For<IStorageService>());

    private Candidate AddCandidate(int id, string fullName, string? address = null, string? userFullName = null,
        string? objective = null, string? summary = null, string? skills = null,
        CandidateVisibilityStatus visibility = CandidateVisibilityStatus.PUBLIC)
    {
        var candidate = new Candidate
        {
            Id = id,
            FullName = fullName,
            Objective = objective,
            ExperienceSummary = summary,
            Skills = skills,
            VisibilityStatus = visibility,
            User = NewUser(id, userFullName, address)
        };
        _context.Candidates.Add(candidate);
        return candidate;
    }

    private void AddExperience(int candidateId, DateTime start, DateTime? end, string position = "Dev", string company = "ACME") =>
        _context.Set<CandidateExperience>().Add(new CandidateExperience
        {
            CandidateId = candidateId, StartDate = start, EndDate = end, Position = position, CompanyName = company
        });

    private async Task<List<int>> SearchIdsAsync(SearchCandidatesQuery query) =>
        (await SearchHandler.Handle(query, CancellationToken.None)).Items.Select(i => i.Id).ToList();

    [Fact]
    public async Task SearchCandidates_TuKhoa_TimTrongTenMucTieuKinhNghiemKyNangVaViTri()
    {
        LoginAs(1, isAdmin: true);
        AddCandidate(1, "Lập trình viên Golang");
        AddCandidate(2, "B", userFullName: "golang master");
        AddCandidate(3, "C", objective: "Muốn làm GOLANG");
        AddCandidate(4, "D", summary: "3 năm golang");
        AddCandidate(5, "E", skills: "Java, Golang");
        AddCandidate(6, "F");
        AddCandidate(7, "G");
        AddCandidate(8, "H");
        AddCandidate(9, "Golang riêng tư", visibility: CandidateVisibilityStatus.PRIVATE);
        AddCandidate(10, "Không liên quan", objective: "Kế toán");
        _context.Skills.Add(new Skill { Id = 50, SkillName = "Golang" });
        _context.CandidateSkills.Add(new CandidateSkill { CandidateId = 6, SkillId = 50 });
        AddExperience(7, new DateTime(2020, 1, 1), new DateTime(2021, 1, 1), position: "Golang Engineer");
        AddExperience(8, new DateTime(2020, 1, 1), new DateTime(2021, 1, 1), company: "Golang Studio");
        await _context.SaveChangesAsync();

        var ids = await SearchIdsAsync(new SearchCandidatesQuery(Search: "  golang "));

        ids.Should().Equal(8, 7, 6, 5, 4, 3, 2, 1);
    }

    [Fact]
    public async Task SearchCandidates_NhieuKyNang_PhaiCoDuTatCa()
    {
        LoginAs(1, isAdmin: true);
        AddCandidate(1, "A", skills: "React, Node");
        AddCandidate(2, "B", skills: "React");
        AddCandidate(3, "C", skills: "Node");
        _context.Skills.Add(new Skill { Id = 50, SkillName = "React" });
        _context.CandidateSkills.Add(new CandidateSkill { CandidateId = 3, SkillId = 50 });
        await _context.SaveChangesAsync();

        var ids = await SearchIdsAsync(new SearchCandidatesQuery(Skill: "react, ,NODE"));

        ids.Should().Equal(3, 1);
    }

    [Theory]
    [InlineData("hanoi")]
    [InlineData("HN")]
    [InlineData("ha-noi")]
    [InlineData("Hà Nội")]
    public async Task SearchCandidates_DiaDiemTheoMaHoacTen_KhopMoiTenGoiCuaTinh(string location)
    {
        LoginAs(1, isAdmin: true);
        AddCandidate(1, "A", address: "Cầu Giấy, Hà Nội");
        AddCandidate(2, "B", objective: "Muốn làm việc tại ha noi");
        AddCandidate(3, "C", summary: "Làm việc ở hanoi 3 năm");
        AddCandidate(4, "D", address: "Quận 1, TP. Hồ Chí Minh");
        AddCandidate(5, "E");
        await _context.SaveChangesAsync();

        var ids = await SearchIdsAsync(new SearchCandidatesQuery(Location: location));

        ids.Should().Equal(3, 2, 1);
    }

    [Theory]
    [InlineData("hcm")]
    [InlineData("tphcm")]
    public async Task SearchCandidates_KhoaCuHcm_KhopHoChiMinh(string location)
    {
        LoginAs(1, isAdmin: true);
        AddCandidate(1, "A", address: "Cầu Giấy, Hà Nội");
        AddCandidate(2, "B", address: "Quận 1, Hồ Chí Minh");
        await _context.SaveChangesAsync();

        (await SearchIdsAsync(new SearchCandidatesQuery(Location: location))).Should().Equal(2);
    }

    [Theory]
    [InlineData("danang", "Hải Châu, Đà Nẵng")]
    [InlineData("dn", "Hải Châu, Đà Nẵng")]
    [InlineData("haiphong", "Lê Chân, Hải Phòng")]
    [InlineData("hp", "Lê Chân, Hải Phòng")]
    [InlineData("cantho", "Ninh Kiều, Cần Thơ")]
    [InlineData("ct", "Ninh Kiều, Cần Thơ")]
    public async Task SearchCandidates_KhoaCuCacThanhPhoKhac_KhopDungTinh(string location, string address)
    {
        LoginAs(1, isAdmin: true);
        AddCandidate(1, "A", address: address);
        AddCandidate(2, "B", address: "Cầu Giấy, Hà Nội");
        await _context.SaveChangesAsync();

        (await SearchIdsAsync(new SearchCandidatesQuery(Location: location))).Should().Equal(1);
    }

    [Fact]
    public async Task SearchCandidates_DiaDiemKhongNhanDien_SoKhopNguyenVan()
    {
        LoginAs(1, isAdmin: true);
        AddCandidate(1, "A", address: "Khu công nghệ cao Xyzville");
        AddCandidate(2, "B", address: "Hà Nội");
        await _context.SaveChangesAsync();

        (await SearchIdsAsync(new SearchCandidatesQuery(Location: "XYZVILLE"))).Should().Equal(1);
    }

    [Fact]
    public async Task SearchCandidates_LocSoNamKinhNghiem_TinhTuMocThoiGianVaPhanTrang()
    {
        LoginAs(1, isAdmin: true);
        AddCandidate(1, "1 năm");                // 12 tháng
        AddCandidate(2, "3 năm");                // 2 đoạn 18 + 18 tháng
        AddCandidate(3, "6 năm");                // đang làm (EndDate null)
        AddCandidate(4, "Mốc ngược");            // EndDate < StartDate -> 0
        AddExperience(1, new DateTime(2020, 1, 1), new DateTime(2021, 1, 1));
        AddExperience(2, new DateTime(2015, 1, 1), new DateTime(2016, 7, 1));
        AddExperience(2, new DateTime(2017, 1, 1), new DateTime(2018, 7, 1));
        AddExperience(3, DateTime.Now.AddYears(-6), null);
        AddExperience(4, new DateTime(2022, 1, 1), new DateTime(2020, 1, 1));
        await _context.SaveChangesAsync();

        var result = await SearchHandler.Handle(new SearchCandidatesQuery(MinYearsExp: 1, MaxYearsExp: 5), CancellationToken.None);
        result.Items.Select(i => (i.Id, i.TotalYearsExperience)).Should().Equal((2, 3), (1, 1));
        result.Meta.Total.Should().Be(2);

        var page2 = await SearchHandler.Handle(new SearchCandidatesQuery(Page: 2, PageSize: 1, MinYearsExp: 1), CancellationToken.None);
        page2.Items.Select(i => i.Id).Should().Equal(2);
        page2.Meta.Total.Should().Be(3);

        var none = await SearchHandler.Handle(new SearchCandidatesQuery(Page: 5, MinYearsExp: 1), CancellationToken.None);
        none.Items.Should().BeEmpty();
        none.Meta.Total.Should().Be(3);
    }

    [Theory]
    [InlineData("Có 1 năm kinh nghiệm", 1)]
    [InlineData("1 year of work", 1)]
    [InlineData("2 năm", 2)]
    [InlineData("2 years", 2)]
    [InlineData("2+ dự án", 2)]
    [InlineData("3 năm", 3)]
    [InlineData("3 years", 3)]
    [InlineData("3+", 3)]
    [InlineData("4 năm", 4)]
    [InlineData("4 years", 4)]
    [InlineData("5 năm", 5)]
    [InlineData("5 years", 5)]
    [InlineData("5+", 5)]
    [InlineData("Senior developer", 5)]
    [InlineData("Team LEAD", 5)]
    [InlineData("mới ra trường", 0)]
    public async Task SearchCandidates_KhongCoMocKinhNghiem_UocLuongTuTomTat(string summary, int expectedYears)
    {
        LoginAs(1, isAdmin: true);
        AddCandidate(1, "A", summary: summary);
        await _context.SaveChangesAsync();

        var exact = await SearchHandler.Handle(new SearchCandidatesQuery(MinYearsExp: expectedYears, MaxYearsExp: expectedYears), CancellationToken.None);

        exact.Items.Should().ContainSingle().Which.TotalYearsExperience.Should().Be(expectedYears);
    }

    [Theory]
    [InlineData("Junior", new[] { 1, 2 })]
    [InlineData("fresher", new[] { 1, 2 })]
    [InlineData("Mid-level", new[] { 2, 3 })]
    [InlineData("Senior", new[] { 5, 8 })] // senior: 5-8 năm (trùng biên 8 với lead)
    [InlineData("Lead", new[] { 8 })]
    [InlineData("Manager", new[] { 8 })]
    [InlineData("Intern", new[] { 1, 2, 3, 5, 8 })] // cấp bậc không nhận diện -> không lọc
    public async Task SearchCandidates_LocTheoCapBac_DungKhoangSoNam(string level, int[] expectedYears)
    {
        LoginAs(1, isAdmin: true);
        foreach (var years in new[] { 1, 2, 3, 5, 8 })
        {
            AddCandidate(years, $"UV {years}");
            AddExperience(years, new DateTime(2010, 1, 1), new DateTime(2010 + years, 1, 1));
        }
        await _context.SaveChangesAsync();

        var result = await SearchHandler.Handle(new SearchCandidatesQuery(Level: $"  {level} ", PageSize: 50), CancellationToken.None);

        result.Items.Select(i => i.TotalYearsExperience).Should().BeEquivalentTo(expectedYears);
    }

    [Fact]
    public async Task SearchCandidates_NgoaiKhoangMinMax_BiLoai()
    {
        LoginAs(1, isAdmin: true);
        AddCandidate(1, "A", summary: "2 năm");
        AddCandidate(2, "B", summary: "5 năm");
        await _context.SaveChangesAsync();

        (await SearchIdsAsync(new SearchCandidatesQuery(MinYearsExp: 3))).Should().Equal(2);
        (await SearchIdsAsync(new SearchCandidatesQuery(MaxYearsExp: 3))).Should().Equal(1);
    }

    [Fact]
    public async Task SearchCandidates_Admin_ThayLienHeVaAnhXaKinhNghiemMoiNhatCvMacDinhKyNang()
    {
        LoginAs(1, isAdmin: true);
        var c = AddCandidate(1, "", address: "Hà Nội", userFullName: "Tên tài khoản", skills: "SQL, c#, Docker");
        c.User.AvatarUrl = "/u.png";
        c.Gender = Gender.FEMALE;
        AddExperience(1, new DateTime(2015, 1, 1), new DateTime(2018, 1, 1), "Junior", "Công ty Cũ");
        AddExperience(1, new DateTime(2018, 1, 1), null, "Senior", "Công ty Hiện tại");
        _context.CandidateCvs.AddRange(
            new CandidateCv { Id = 11, CandidateId = 1, CvTitle = "CV cũ", FileUrl = "/old.pdf" },
            new CandidateCv { Id = 12, CandidateId = 1, CvTitle = "CV mới nhất", FileUrl = "/new.pdf" });
        _context.Skills.Add(new Skill { Id = 50, SkillName = "C#" });
        _context.CandidateSkills.Add(new CandidateSkill { CandidateId = 1, SkillId = 50 });
        await _context.SaveChangesAsync();

        var dto = (await SearchHandler.Handle(new SearchCandidatesQuery(), CancellationToken.None)).Items.Single();

        dto.FullName.Should().Be("Tên tài khoản");
        dto.AvatarUrl.Should().Be("/u.png");
        dto.Gender.Should().Be("FEMALE");
        dto.CurrentPosition.Should().Be("Senior");   // kinh nghiệm đang làm (EndDate null) là mới nhất
        dto.CurrentCompany.Should().Be("Công ty Hiện tại");
        dto.Location.Should().Be("Hà Nội");
        dto.DefaultCvTitle.Should().Be("CV mới nhất"); // không có CV mặc định -> CV id lớn nhất
        dto.DefaultCvUrl.Should().Be("/new.pdf");
        dto.IsContactUnlocked.Should().BeTrue();
        dto.Email.Should().Be("u1@test.com");
        dto.PhoneNumber.Should().Be("0900000001");
        dto.Skills.Should().Equal("C#", "SQL", "Docker"); // gộp kỹ năng, bỏ trùng không phân biệt hoa thường
    }

    [Fact]
    public async Task SearchCandidates_KhongPhaiNhaTuyenDung_AnLienHeVaCv()
    {
        // Người dùng không thuộc công ty nào (vd. ứng viên khác) không được xem liên hệ
        LoginAs(77);
        AddCandidate(1, "A");
        _context.CandidateCvs.Add(new CandidateCv { Id = 11, CandidateId = 1, CvTitle = "CV", FileUrl = "/cv.pdf", IsDefault = true });
        await _context.SaveChangesAsync();

        var dto = (await SearchHandler.Handle(new SearchCandidatesQuery(), CancellationToken.None)).Items.Single();

        dto.IsContactUnlocked.Should().BeFalse();
        dto.Email.Should().BeNull();
        dto.PhoneNumber.Should().BeNull();
        dto.DefaultCvUrl.Should().BeNull();
        dto.DefaultCvTitle.Should().Be("CV");
    }

    [Fact]
    public async Task SearchCandidates_NtdCongTy_ChiThayLienHeUngVienDaMoKhoaHoacDaUngTuyenVaoCongTyMinh()
    {
        LoginAs(100);
        _context.Users.AddRange(NewUser(100), NewUser(200));
        _context.Employers.AddRange(
            new Employer { Id = 10, UserId = 100, CompanyId = 1 },
            new Employer { Id = 20, UserId = 200, CompanyId = 2 });
        _context.Companies.AddRange(
            new Company { Id = 1, Code = "C1", Name = "Một", Industry = "IT", SizeRange = "1", Address = "HN", AddressList = "HN" },
            new Company { Id = 2, Code = "C2", Name = "Hai", Industry = "IT", SizeRange = "1", Address = "HN", AddressList = "HN" });
        _context.Jobs.AddRange(
            new Job { Id = 1, CompanyId = 1, EmployerId = 10, Title = "Job 1" },
            new Job { Id = 2, CompanyId = 2, EmployerId = 20, Title = "Job 2" });
        AddCandidate(1, "Đã mở khóa");
        AddCandidate(2, "Đã ứng tuyển");
        AddCandidate(3, "Mở khóa bởi công ty khác");
        AddCandidate(4, "Ứng tuyển công ty khác");
        _context.CandidateContactUnlocks.AddRange(
            new CandidateContactUnlock { CompanyId = 1, CandidateId = 1, UnlockedByUserId = 100, UnlockedAt = DateTime.Now },
            new CandidateContactUnlock { CompanyId = 2, CandidateId = 3, UnlockedByUserId = 200, UnlockedAt = DateTime.Now });
        _context.Applications.AddRange(
            new ApplicationEntity { Id = 1, JobId = 1, CandidateId = 2, CandidateCvId = 0 },
            new ApplicationEntity { Id = 2, JobId = 2, CandidateId = 4, CandidateCvId = 0 });
        await _context.SaveChangesAsync();

        var items = (await SearchHandler.Handle(new SearchCandidatesQuery(), CancellationToken.None)).Items;

        items.ToDictionary(i => i.Id, i => i.IsContactUnlocked).Should().BeEquivalentTo(new Dictionary<int, bool>
        {
            [1] = true, [2] = true, [3] = false, [4] = false
        });
        items.Single(i => i.Id == 1).Email.Should().Be("u1@test.com");
        items.Single(i => i.Id == 3).Email.Should().BeNull();
    }

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(-1, 1000, 1, 100)]
    public async Task SearchCandidates_ThamSoPhanTrangNgoaiKhoang_DuocChuanHoa(int page, int pageSize, int expectedPage, int expectedSize)
    {
        LoginAs(1, isAdmin: true);
        AddCandidate(1, "A");
        AddCandidate(2, "B");
        await _context.SaveChangesAsync();

        var result = await SearchHandler.Handle(new SearchCandidatesQuery(page, pageSize), CancellationToken.None);

        result.Meta.Page.Should().Be(expectedPage);
        result.Meta.PageSize.Should().Be(expectedSize);
        result.Meta.Total.Should().Be(2);
    }

    // ===== Bổ sung các ca còn thiếu trong test plan =====

    // CV-UT-056
    [Fact]
    public async Task GetCandidateCvs_CvDaXoaMem_KhongTraVe()
    {
        _context.Candidates.Add(new Candidate { Id = 1, FullName = "A" });
        _context.CandidateCvs.AddRange(
            new CandidateCv { Id = 11, CandidateId = 1, CvTitle = "Còn", IsDefault = true },
            new CandidateCv { Id = 12, CandidateId = 1, CvTitle = "Đã xoá", DeletedAt = DateTime.Now.AddDays(-1) });
        await _context.SaveChangesAsync();
        LoginAs(1);

        var result = await new GetCandidateCvsHandler(_context, _currentUser, Substitute.For<IStorageService>()).Handle(new GetCandidateCvsQuery(), CancellationToken.None);

        result.Select(c => c.Id).Should().Equal(11);
    }

    // CV-UT-079
    [Fact]
    public async Task SearchCandidates_TrangVuotTongSo_TraVeRongGiuTongSo()
    {
        for (var id = 1; id <= 3; id++)
        {
            _context.Candidates.Add(new Candidate { Id = id, FullName = $"Ứng viên {id}", VisibilityStatus = CandidateVisibilityStatus.PUBLIC, User = NewUser(id) });
        }
        await _context.SaveChangesAsync();
        LoginAs(999, isAdmin: true);

        var result = await new SearchCandidatesHandler(_context, _currentUser, Substitute.For<IStorageService>()).Handle(new SearchCandidatesQuery(Page: 5), CancellationToken.None);

        result.Items.Should().BeEmpty();
        result.Meta.Total.Should().Be(3);
    }

    // CV-UT-080
    [Fact]
    public async Task SearchCandidates_UngVienDaXoaMem_KhongTraVe()
    {
        _context.Candidates.AddRange(
            new Candidate { Id = 1, FullName = "Còn", VisibilityStatus = CandidateVisibilityStatus.PUBLIC, User = NewUser(1) },
            new Candidate { Id = 2, FullName = "Đã xoá", VisibilityStatus = CandidateVisibilityStatus.PUBLIC, User = NewUser(2), DeletedAt = DateTime.Now.AddDays(-1) });
        await _context.SaveChangesAsync();
        LoginAs(999, isAdmin: true);

        var result = await new SearchCandidatesHandler(_context, _currentUser, Substitute.For<IStorageService>()).Handle(new SearchCandidatesQuery(), CancellationToken.None);

        result.Items.Select(i => i.Id).Should().Equal(1);
        result.Meta.Total.Should().Be(1);
    }
}
