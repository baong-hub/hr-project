using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Applications;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Applications;

/// <summary>
/// Kiểm thử GetApplicationsQueryHandler / GetApplicationByIdQueryHandler và các hàm tĩnh dùng chung
/// (CalculateMatchScore, BuildTimeline): phân quyền theo vai trò, lọc, tìm kiếm và ánh xạ DTO.
/// </summary>
public class ApplicationQueriesCoverageTests : IDisposable
{
    // Dữ liệu mẫu: 2 công ty, mỗi công ty 1 NTD; 2 ứng viên; 3 đơn ứng tuyển
    private const int RoleSuperAdmin = 1, RoleEmployer = 2, RoleCandidate = 3, RoleCandidateEn = 4, RoleOther = 5;
    private const int CompanyA = 1, CompanyB = 2;
    private const int AdminUserId = 100, EmployerAUserId = 200, EmployerBUserId = 201, OutsiderUserId = 250;
    private const int CandidateAId = 300, CandidateBId = 301;
    private const int EmployerAId = 10, EmployerBId = 11;
    private const int JobA = 1, JobB = 2;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;

    public ApplicationQueriesCoverageTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new ApplicationDbContext(options);
        _currentUser = Substitute.For<ICurrentUserService>();
        Seed();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void Seed()
    {
        _context.Roles.AddRange(
            new Role { Id = RoleSuperAdmin, Name = "Super Admin" },
            new Role { Id = RoleEmployer, Name = "Nhà tuyển dụng" },
            new Role { Id = RoleCandidate, Name = "Ứng viên" },
            new Role { Id = RoleCandidateEn, Name = "CANDIDATE" },
            new Role { Id = RoleOther, Name = "Khác" });

        _context.Users.AddRange(
            new User { Id = AdminUserId, Username = "root", Email = "root@hr.vn", RoleId = RoleSuperAdmin, FullName = "Quản trị" },
            new User { Id = EmployerAUserId, Username = "ntd_a", Email = "ntd.a@a.vn", RoleId = RoleEmployer, FullName = "NTD A" },
            new User { Id = EmployerBUserId, Username = "ntd_b", Email = "ntd.b@b.vn", RoleId = RoleEmployer, FullName = "NTD B" },
            new User { Id = OutsiderUserId, Username = "khach", Email = "khach@x.vn", RoleId = RoleOther, FullName = "Khách" },
            new User { Id = CandidateAId, Username = "uv_a", Email = "an.nguyen@mail.vn", RoleId = RoleOther, FullName = "Nguyễn Văn An", AvatarUrl = "user-avatar.png" },
            new User { Id = CandidateBId, Username = "uv_b", Email = "binh.tran@mail.vn", RoleId = RoleOther, FullName = null });

        _context.Companies.AddRange(
            new Company { Id = CompanyA, Name = "Công ty A" },
            new Company { Id = CompanyB, Name = "Công ty B" });

        _context.Employers.AddRange(
            new Employer { Id = EmployerAId, UserId = EmployerAUserId, CompanyId = CompanyA },
            new Employer { Id = EmployerBId, UserId = EmployerBUserId, CompanyId = CompanyB });

        _context.Candidates.AddRange(
            new Candidate { Id = CandidateAId, FullName = "An (hồ sơ)", Skills = "C#, SQL", AvatarUrl = "candidate-avatar.png" },
            new Candidate { Id = CandidateBId, FullName = "Trần Bình", AvatarUrl = "binh.png" });

        _context.CandidateCvs.AddRange(
            new CandidateCv { Id = 50, CandidateId = CandidateAId, CvTitle = "CV Backend", FileUrl = "cv-a.pdf" },
            new CandidateCv { Id = 51, CandidateId = CandidateBId, CvTitle = "CV Kế toán", FileUrl = null });

        _context.Jobs.AddRange(
            new Job { Id = JobA, CompanyId = CompanyA, EmployerId = EmployerAId, Title = "Lập trình viên .NET", Requirements = "C#, SQL", Status = JobStatus.PUBLISHED, ExpiredAt = DateTime.Today.AddDays(10) },
            new Job { Id = JobB, CompanyId = CompanyB, EmployerId = EmployerBId, Title = "Kế toán tổng hợp", Requirements = "Excel", Status = JobStatus.PUBLISHED, ExpiredAt = DateTime.Today.AddDays(10) });

        var baseTime = new DateTime(2026, 12, 1, 9, 0, 0);
        _context.Applications.AddRange(
            new ApplicationEntity
            {
                Id = 1, JobId = JobA, CandidateId = CandidateAId, CandidateCvId = 50, Status = ApplicationStatus.APPLIED,
                AppliedAt = baseTime, MatchScore = 77, AiSummary = "Phù hợp",
                AiStrengthsJson = JsonSerializer.Serialize(new List<string> { "C#" }),
                AiGapsJson = JsonSerializer.Serialize(new List<string> { "Docker" }),
                CoverLetter = "Thư xin việc"
            },
            new ApplicationEntity
            {
                Id = 2, JobId = JobB, CandidateId = CandidateBId, CandidateCvId = 51, Status = ApplicationStatus.REJECTED,
                AppliedAt = baseTime.AddDays(1)
            },
            new ApplicationEntity
            {
                Id = 3, JobId = JobA, CandidateId = CandidateBId, CandidateCvId = 51, Status = ApplicationStatus.SCREENING,
                AppliedAt = baseTime.AddDays(2), ViewedAt = baseTime.AddDays(3)
            });

        _context.SaveChanges();
    }

    private void AddUserRole(int userId, int roleId)
    {
        _context.UserRoles.Add(new UserRole { UserId = userId, RoleId = roleId });
        _context.SaveChanges();
    }

    private Task<List<ApplicationDto>> GetList(int userId, int? jobId = null, string? keyword = null, string? status = null)
    {
        _currentUser.UserId.Returns(userId);
        var handler = new GetApplicationsQueryHandler(_context, _currentUser, Substitute.For<IStorageService>());
        return handler.Handle(new GetApplicationsQuery(jobId, keyword, status), CancellationToken.None);
    }

    // ===================== GetApplicationsQueryHandler: phân quyền =====================

    [Fact]
    public async Task GetApplications_SuperAdminTheoVaiTroChinh_ThayTatCaSapXepMoiNhatTruoc()
    {
        var result = await GetList(AdminUserId);

        result.Select(a => a.Id).Should().Equal(3, 2, 1);
    }

    [Fact]
    public async Task GetApplications_UsernameAdminKhongCoVaiTro_DuocXemTatCa()
    {
        // Tài khoản có username "admin" luôn được coi là Super Admin
        _context.Users.Add(new User { Id = 101, Username = "admin", Email = "admin@hr.vn", RoleId = RoleOther });
        _context.SaveChanges();

        var result = await GetList(101);

        result.Should().HaveCount(3);
    }

    [Fact]
    public async Task GetApplications_SuperAdminQuaBangUserRoles_KhongTrungLapVaiTro()
    {
        // Vai trò chính trùng với vai trò trong UserRoles: không bị thêm lần nữa, vẫn là Super Admin
        AddUserRole(AdminUserId, RoleSuperAdmin);

        var result = await GetList(AdminUserId);

        result.Should().HaveCount(3);
    }

    [Theory]
    [InlineData(RoleCandidate)]
    [InlineData(RoleCandidateEn)]
    public async Task GetApplications_UngVienTheoVaiTro_ChiThayDonCuaMinh(int roleId)
    {
        AddUserRole(CandidateBId, roleId);

        var result = await GetList(CandidateBId);

        result.Select(a => a.Id).Should().BeEquivalentTo(new[] { 2, 3 });
        result.Should().OnlyContain(a => a.CandidateId == CandidateBId);
    }

    [Fact]
    public async Task GetApplications_UngVienChiCoHoSoTrongBangCandidates_ChiThayDonCuaMinh()
    {
        // Không có vai trò ứng viên nhưng có bản ghi Candidate trùng Id => vẫn chỉ thấy đơn của mình
        var result = await GetList(CandidateAId);

        result.Should().ContainSingle().Which.Id.Should().Be(1);
    }

    [Fact]
    public async Task GetApplications_NhaTuyenDung_ChiThayDonCuaCongTyMinh()
    {
        var resultA = await GetList(EmployerAUserId);
        var resultB = await GetList(EmployerBUserId);

        resultA.Select(a => a.Id).Should().BeEquivalentTo(new[] { 1, 3 });
        resultA.Should().OnlyContain(a => a.CompanyName == "Công ty A");
        resultB.Select(a => a.Id).Should().Equal(2);
    }

    [Fact]
    public async Task GetApplications_NguoiDungKhongPhaiNtdKhongPhaiUngVien_TraVeRong()
    {
        var result = await GetList(OutsiderUserId);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task GetApplications_NguoiDungKhongTonTai_TraVeRong()
    {
        var result = await GetList(9999);

        result.Should().BeEmpty();
    }

    // ===================== GetApplicationsQueryHandler: lọc & tìm kiếm =====================

    [Fact]
    public async Task GetApplications_LocTheoJobId_ChiTraDonCuaTinDo()
    {
        var result = await GetList(AdminUserId, jobId: JobB);

        result.Select(a => a.Id).Should().Equal(2);
    }

    [Fact]
    public async Task GetApplications_JobIdBangKhong_BoQuaBoLoc()
    {
        var result = await GetList(AdminUserId, jobId: 0);

        result.Should().HaveCount(3);
    }

    [Theory]
    [InlineData("screening", new[] { 3 })]
    [InlineData("REJECTED", new[] { 2 })]
    [InlineData("khong-hop-le", new[] { 3, 2, 1 })]
    [InlineData("   ", new[] { 3, 2, 1 })]
    public async Task GetApplications_LocTheoTrangThai_KhongPhanBietHoaThuongVaBoQuaGiaTriSai(string status, int[] expectedIds)
    {
        var result = await GetList(AdminUserId, status: status);

        result.Select(a => a.Id).Should().Equal(expectedIds);
    }

    [Theory]
    [InlineData("#APP-3", new[] { 3 })]          // mã đơn
    [InlineData("app-2", new[] { 2 })]           // mã đơn không có dấu #
    [InlineData("  .net  ", new[] { 3, 1 })]     // tiêu đề tin (được trim)
    [InlineData("nguyễn văn", new[] { 1 })]      // tên tài khoản ứng viên
    [InlineData("trần bình", new[] { 3, 2 })]    // tên hồ sơ ứng viên
    [InlineData("binh.tran@", new[] { 3, 2 })]   // email
    [InlineData("cv backend", new[] { 1 })]      // tiêu đề CV
    [InlineData("khongcoketqua", new int[0])]
    public async Task GetApplications_TimTheoTuKhoa_KhopMaDonTieuDeTenEmailHoacCv(string keyword, int[] expectedIds)
    {
        var result = await GetList(AdminUserId, keyword: keyword);

        result.Select(a => a.Id).Should().Equal(expectedIds);
    }

    [Fact]
    public async Task GetApplications_AnhXaDto_DungTruongVaGiaTriDuPhong()
    {
        var result = await GetList(AdminUserId);

        var app1 = result.Single(a => a.Id == 1);
        app1.JobTitle.Should().Be("Lập trình viên .NET");
        app1.CompanyName.Should().Be("Công ty A");
        app1.CandidateName.Should().Be("Nguyễn Văn An");          // ưu tiên tên tài khoản
        app1.CandidateEmail.Should().Be("an.nguyen@mail.vn");
        app1.CandidateAvatarUrl.Should().Be("user-avatar.png");   // ưu tiên ảnh tài khoản
        app1.CvTitle.Should().Be("CV Backend");
        app1.CvFileUrl.Should().Be("cv-a.pdf");
        app1.CoverLetter.Should().Be("Thư xin việc");
        app1.Status.Should().Be("APPLIED");
        app1.MatchScore.Should().Be(77);                          // điểm đã lưu được giữ nguyên
        app1.AiSummary.Should().Be("Phù hợp");
        app1.AiStrengths.Should().Equal("C#");
        app1.AiGaps.Should().Equal("Docker");
        app1.Timeline.Should().NotBeNull();

        var app2 = result.Single(a => a.Id == 2);
        app2.CandidateName.Should().Be("Trần Bình");              // tài khoản không có tên => tên hồ sơ
        app2.CandidateAvatarUrl.Should().Be("binh.png");          // tài khoản không có ảnh => ảnh hồ sơ ứng viên
        app2.CvFileUrl.Should().BeEmpty();
        app2.AiStrengths.Should().BeNull();
        app2.AiGaps.Should().BeNull();
        app2.MatchScore.Should().BeInRange(0, 100);               // chưa có điểm => tính tự động
        app2.Timeline!.Last().Stage.Should().Be("REJECTED");
    }

    [Fact]
    public async Task GetApplications_TepCvMat_BaoCvFileMissing()
    {
        var storage = Substitute.For<IStorageService>();
        storage.FileExists("cv-a.pdf").Returns(false);
        _currentUser.UserId.Returns(AdminUserId);

        var result = await new GetApplicationsQueryHandler(_context, _currentUser, storage)
            .Handle(new GetApplicationsQuery(null, null, null), CancellationToken.None);

        result.Single(a => a.Id == 1).CvFileMissing.Should().BeTrue();   // có đường dẫn nhưng tệp không còn
        result.Single(a => a.Id == 2).CvFileMissing.Should().BeFalse();  // CV không có tệp: không phải "mất tệp"
    }

    [Fact]
    public async Task GetApplicationById_TepCvCon_KhongBaoMat()
    {
        var storage = Substitute.For<IStorageService>();
        storage.FileExists("cv-a.pdf").Returns(true);
        _currentUser.UserId.Returns(AdminUserId);
        _currentUser.IsAdmin.Returns(true);

        var result = await new GetApplicationByIdQueryHandler(_context, _currentUser, storage)
            .Handle(new GetApplicationByIdQuery(1), CancellationToken.None);

        result!.CvFileMissing.Should().BeFalse();
    }

    // ===================== GetApplicationByIdQueryHandler =====================

    private Task<ApplicationDto?> GetById(int id, int userId, bool isAdmin = false)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(isAdmin);
        var handler = new GetApplicationByIdQueryHandler(_context, _currentUser, Substitute.For<IStorageService>());
        return handler.Handle(new GetApplicationByIdQuery(id), CancellationToken.None);
    }

    [Fact]
    public async Task GetApplicationById_KhongTonTai_TraVeNull()
    {
        var result = await GetById(999, AdminUserId, isAdmin: true);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetApplicationById_NtdCongTyKhac_TraVeNullChongIdor()
    {
        // Đơn 1 thuộc công ty A, NTD công ty B không được xem
        var result = await GetById(1, EmployerBUserId);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetApplicationById_UngVienKhac_TraVeNull()
    {
        var result = await GetById(1, CandidateBId);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetApplicationById_ChuaDangNhap_TraVeNull()
    {
        var result = await GetById(1, 0);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetApplicationById_ChinhUngVien_TraVeChiTietDayDu()
    {
        var result = await GetById(1, CandidateAId);

        result.Should().NotBeNull();
        result!.Id.Should().Be(1);
        result.JobTitle.Should().Be("Lập trình viên .NET");
        result.CompanyName.Should().Be("Công ty A");
        result.CandidateName.Should().Be("Nguyễn Văn An");
        result.CandidateEmail.Should().Be("an.nguyen@mail.vn");
        result.CandidateAvatarUrl.Should().Be("user-avatar.png");
        result.CvTitle.Should().Be("CV Backend");
        result.CvFileUrl.Should().Be("cv-a.pdf");
        result.MatchScore.Should().Be(77);
        result.AiStrengths.Should().Equal("C#");
        result.AiGaps.Should().Equal("Docker");
        result.Timeline!.Single(t => t.IsCurrent).Stage.Should().Be("APPLIED");
    }

    [Fact]
    public async Task GetApplicationById_NtdCuaCongTy_TraVeVaTinhDiemKhiChuaCo()
    {
        var result = await GetById(3, EmployerAUserId);

        result.Should().NotBeNull();
        result!.CandidateName.Should().Be("Trần Bình");
        result.CvFileUrl.Should().BeEmpty();
        result.AiStrengths.Should().BeNull();
        result.AiGaps.Should().BeNull();
        result.MatchScore.Should().NotBeNull();
        result.ViewedAt.Should().NotBeNull();
        result.Timeline!.Single(t => t.Stage == "SCREENING").AchievedAt.Should().Be(result.ViewedAt);
    }

    [Fact]
    public async Task GetApplicationById_Admin_XemDuocDonBatKy()
    {
        var result = await GetById(2, AdminUserId, isAdmin: true);

        result.Should().NotBeNull();
        result!.Status.Should().Be("REJECTED");
    }

    // ===================== CalculateMatchScore =====================

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void CalculateMatchScore_UngVienChuaCoKyNang_TraDiemTrongKhoang45Den64(string? skills)
    {
        var score = GetApplicationsQueryHandler.CalculateMatchScore("Kế toán", "Excel", skills, null);

        score.Should().BeInRange(45, 64);
        // Cùng tiêu đề tin => cùng điểm (seed cố định theo tiêu đề)
        GetApplicationsQueryHandler.CalculateMatchScore("Kế toán", "Excel", skills, null).Should().Be(score);
    }

    [Fact]
    public void CalculateMatchScore_TinKhongCoTuKhoa_Tra100()
    {
        // Mọi từ đều có độ dài 1 hoặc rỗng => không có từ khóa yêu cầu
        var score = GetApplicationsQueryHandler.CalculateMatchScore("", "a, b", "react", null);

        score.Should().Be(100);
    }

    [Fact]
    public void CalculateMatchScore_KhopMotPhanTuKhoa_CongThem45()
    {
        // Từ khóa yêu cầu: "sql", "dev" (chữ "c" của C# bị loại vì quá ngắn) => khớp 1/2 = 50% => 50 + 45 = 95
        var score = GetApplicationsQueryHandler.CalculateMatchScore("Dev", "C#, SQL", "sql", null);

        score.Should().Be(95);
    }

    [Fact]
    public void CalculateMatchScore_KhopToanBo_GioiHan96()
    {
        var score = GetApplicationsQueryHandler.CalculateMatchScore("Dev", "SQL", "sql", "dev 5 năm");

        score.Should().Be(96);
    }

    [Fact]
    public void CalculateMatchScore_KhongKhopNhungCoKyNangIt_TinhTheoSoKyNangIt()
    {
        // Không khớp từ khóa nào, nhưng có 2 kỹ năng IT phổ biến => 55 + 2*8 = 71
        var score = GetApplicationsQueryHandler.CalculateMatchScore("Kế toán", "Excel", "react, docker", null);

        score.Should().Be(71);
    }

    [Fact]
    public void CalculateMatchScore_KhongKhopVaKhongCoKyNangIt_TraDiemTrongKhoang50Den69()
    {
        var score = GetApplicationsQueryHandler.CalculateMatchScore("Kế toán", "Excel", "nấu ăn", "đầu bếp");

        score.Should().BeInRange(50, 69);
    }

    [Fact]
    public void CalculateMatchScore_NhieuKyNangIt_GioiHan98()
    {
        // 6 kỹ năng IT => 55 + 48 = 103 => bị chặn ở 98
        var score = GetApplicationsQueryHandler.CalculateMatchScore("Kế toán", "Excel", "react node java sql docker aws", null);

        score.Should().Be(98);
    }

    // ===================== BuildTimeline =====================

    [Fact]
    public void BuildTimeline_DangPhongVan_HoanThanhCacBuocTruocVaDanhDauBuocHienTai()
    {
        var applied = new DateTime(2026, 1, 1);
        var viewed = new DateTime(2026, 1, 2);

        var timeline = GetApplicationsQueryHandler.BuildTimeline(ApplicationStatus.INTERVIEW, applied, viewed);

        timeline.Should().HaveCount(6);
        timeline.Select(t => t.IsCompleted).Should().Equal(true, true, true, true, false, false);
        timeline.Single(t => t.IsCurrent).Stage.Should().Be("INTERVIEW");
        timeline[0].AchievedAt.Should().Be(applied);
        timeline[1].AchievedAt.Should().Be(viewed);
        timeline.Skip(2).Should().OnlyContain(t => t.AchievedAt == null);
    }

    [Fact]
    public void BuildTimeline_ChuaXem_BuocSangLocKhongCoThoiDiem()
    {
        var timeline = GetApplicationsQueryHandler.BuildTimeline(ApplicationStatus.APPLIED, DateTime.Today, null);

        timeline[1].AchievedAt.Should().BeNull();
        timeline[0].IsCurrent.Should().BeTrue();
    }

    [Theory]
    [InlineData(ApplicationStatus.REJECTED, "REJECTED", "Chưa phù hợp")]
    [InlineData(ApplicationStatus.WITHDRAWN, "WITHDRAWN", "Đã rút ứng tuyển")]
    public void BuildTimeline_TrangThaiKetThucNgoaiPipeline_ThemBuocCuoiVaKhongBuocNaoHoanThanh(
        ApplicationStatus status, string stage, string stageName)
    {
        var timeline = GetApplicationsQueryHandler.BuildTimeline(status, DateTime.Today, null);

        timeline.Should().HaveCount(7);
        timeline.Take(6).Should().OnlyContain(t => !t.IsCompleted && !t.IsCurrent);
        var last = timeline.Last();
        last.Stage.Should().Be(stage);
        last.StageName.Should().Be(stageName);
        last.IsCompleted.Should().BeTrue();
        last.IsCurrent.Should().BeTrue();
    }

    [Fact]
    public void BuildTimeline_DaTuyen_TatCaBuocHoanThanh()
    {
        var timeline = GetApplicationsQueryHandler.BuildTimeline(ApplicationStatus.HIRED, DateTime.Today, null);

        timeline.Should().HaveCount(6).And.OnlyContain(t => t.IsCompleted);
        timeline.Last().IsCurrent.Should().BeTrue();
    }
}
