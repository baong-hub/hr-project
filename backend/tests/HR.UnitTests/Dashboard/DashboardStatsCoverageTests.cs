using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Dashboard;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Dashboard;

/// <summary>
/// Kiểm thử số liệu dashboard theo vai trò: ứng viên, nhà tuyển dụng, Super Admin.
/// </summary>
public class DashboardStatsCoverageTests : IDisposable
{
    private const int CompanyId = 1;
    private const int OtherCompanyId = 2;
    private const int EmployerUserId = 100;
    private const int CandidateUserId = 500;
    private const int OtherCandidateUserId = 501;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private int _nextApplicationId = 1;

    public DashboardStatsCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        _context.Roles.Add(new Role { Id = 1, Name = "Super Admin" });
        _context.Roles.Add(new Role { Id = 2, Name = "Nhà tuyển dụng" });
        _context.Roles.Add(new Role { Id = 3, Name = "Ứng viên" });

        _context.Companies.Add(new Company { Id = CompanyId, Code = "C1", Name = "Tech Corp", IsVerified = true });
        _context.Companies.Add(new Company { Id = OtherCompanyId, Code = "C2", Name = "Other Corp", IsVerified = false });
        _context.Companies.Add(new Company { Id = 3, Code = "C3", Name = "New Corp", IsVerified = false });

        AddUser(EmployerUserId, "ntd@tech.vn", 2);
        _context.Employers.Add(new Employer { Id = 10, UserId = EmployerUserId, CompanyId = CompanyId });
        _context.Users.Add(new User { Id = 200, Username = "ntd@other.vn", Email = "ntd@other.vn" });
        _context.Employers.Add(new Employer { Id = 20, UserId = 200, CompanyId = OtherCompanyId });

        AddCandidate(CandidateUserId);
        AddCandidate(OtherCandidateUserId);

        // Tin công ty 1: 2 đang đăng, 1 nháp; công ty 2: 1 đang đăng
        AddJob(1, CompanyId, JobStatus.PUBLISHED);
        AddJob(2, CompanyId, JobStatus.PUBLISHED);
        AddJob(3, CompanyId, JobStatus.DRAFT);
        AddJob(4, OtherCompanyId, JobStatus.PUBLISHED);

        // Hồ sơ vào công ty 1: 1 APPLIED, 2 SHORTLISTED, 1 HIRED; vào công ty 2: 1 SHORTLISTED
        var appliedToJob1 = AddApplication(1, CandidateUserId, ApplicationStatus.APPLIED);
        AddApplication(2, CandidateUserId, ApplicationStatus.SHORTLISTED);
        AddApplication(1, OtherCandidateUserId, ApplicationStatus.SHORTLISTED);
        AddApplication(2, OtherCandidateUserId, ApplicationStatus.HIRED);
        AddApplication(4, CandidateUserId, ApplicationStatus.SHORTLISTED);

        // Phỏng vấn của ứng viên 500: 2 đã lên lịch, 1 đã hủy; ứng viên 501: 1 đã lên lịch
        AddInterview(1, appliedToJob1, InterviewStatus.INTERVIEW_SCHEDULED);
        AddInterview(2, 2, InterviewStatus.INTERVIEW_SCHEDULED);
        AddInterview(3, 2, InterviewStatus.CANCELLED);
        AddInterview(4, 3, InterviewStatus.INTERVIEW_SCHEDULED);

        _context.SavedJobs.Add(new SavedJob { CandidateId = CandidateUserId, JobId = 1 });
        _context.SavedJobs.Add(new SavedJob { CandidateId = CandidateUserId, JobId = 4 });
        _context.SavedJobs.Add(new SavedJob { CandidateId = OtherCandidateUserId, JobId = 2 });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    // ===== Helpers =====

    private void AddUser(int id, string username, params int[] roleIds)
    {
        _context.Users.Add(new User { Id = id, Username = username, Email = username });
        foreach (var roleId in roleIds) _context.UserRoles.Add(new UserRole { UserId = id, RoleId = roleId });
    }

    private void AddCandidate(int id)
    {
        AddUser(id, $"uv{id}@mail.vn", 3);
        _context.Candidates.Add(new Candidate { Id = id, FullName = $"Ứng viên {id}" });
    }

    private void AddJob(int id, int companyId, JobStatus status) =>
        _context.Jobs.Add(new Job
        {
            Id = id, CompanyId = companyId, EmployerId = companyId == CompanyId ? 10 : 20,
            Title = $"Job {id}", Status = status, ExpiredAt = DateTime.Today.AddDays(30)
        });

    private int AddApplication(int jobId, int candidateId, ApplicationStatus status)
    {
        var id = _nextApplicationId++;
        _context.Applications.Add(new ApplicationEntity { Id = id, JobId = jobId, CandidateId = candidateId, CandidateCvId = 1, Status = status });
        return id;
    }

    private void AddInterview(int id, int applicationId, InterviewStatus status) =>
        _context.Interviews.Add(new Interview
        {
            Id = id, ApplicationId = applicationId, RoundName = "Vòng 1", InterviewerId = 10, Status = status,
            StartTime = DateTime.Now.AddDays(1), EndTime = DateTime.Now.AddDays(1).AddHours(1)
        });

    private Task<DashboardStatsDto> Run(int userId, bool isAdmin = false)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(isAdmin);
        return new GetDashboardStatsQueryHandler(_context, _currentUser).Handle(new GetDashboardStatsQuery(), CancellationToken.None);
    }

    // ===== Tests =====

    [Fact]
    public async Task Handle_NguoiDungKhongTonTai_VaiTroUngVienVaToanSo0()
    {
        var dto = await Run(0);

        dto.Should().Be(new DashboardStatsDto("CANDIDATE", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0));
    }

    [Fact]
    public async Task Handle_UngVien_ChiDemDuLieuCuaChinhMinh()
    {
        var dto = await Run(CandidateUserId);

        dto.UserRole.Should().Be("CANDIDATE");
        dto.AppliedJobsCount.Should().Be(3);
        dto.InterviewsScheduledCount.Should().Be(2); // phỏng vấn đã hủy không tính
        dto.SavedJobsCount.Should().Be(2);
        // Không lộ số liệu nhà tuyển dụng / admin
        dto.ActiveJobsCount.Should().Be(0);
        dto.TotalApplicantsCount.Should().Be(0);
        dto.TotalCandidatesCount.Should().Be(0);
    }

    [Fact]
    public async Task Handle_VaiTroUngVienNhungChuaCoHoSo_SoLieuBang0()
    {
        AddUser(600, "moi@mail.vn", 3);
        _context.SaveChanges();

        var dto = await Run(600);

        dto.UserRole.Should().Be("CANDIDATE");
        dto.AppliedJobsCount.Should().Be(0);
        dto.SavedJobsCount.Should().Be(0);
    }

    [Fact]
    public async Task Handle_NhaTuyenDung_DemTinVaHoSoCuaCongTyMinh()
    {
        var dto = await Run(EmployerUserId);

        dto.UserRole.Should().Be("EMPLOYER");
        dto.ActiveJobsCount.Should().Be(2);       // tin nháp không tính
        dto.TotalApplicantsCount.Should().Be(4);  // hồ sơ vào công ty khác không tính
        dto.ShortlistedCount.Should().Be(2);
        dto.HiredCount.Should().Be(1);
        dto.AppliedJobsCount.Should().Be(0);
        dto.TotalJobsCount.Should().Be(0);        // số liệu toàn hệ thống chỉ dành cho Admin
    }

    [Fact]
    public async Task Handle_VaiTroNhaTuyenDungNhungChuaCoHoSoCongTy_SoLieuBang0()
    {
        AddUser(700, "ntd-moi@mail.vn", 2);
        _context.SaveChanges();

        var dto = await Run(700);

        dto.UserRole.Should().Be("EMPLOYER");
        dto.ActiveJobsCount.Should().Be(0);
        dto.TotalApplicantsCount.Should().Be(0);
        dto.ShortlistedCount.Should().Be(0);
        dto.HiredCount.Should().Be(0);
    }

    [Fact]
    public async Task Handle_VuaLaNhaTuyenDungVuaLaUngVien_UuTienVaiTroNhaTuyenDungVaCoCaHaiSoLieu()
    {
        _context.UserRoles.Add(new UserRole { UserId = EmployerUserId, RoleId = 3 });
        _context.Candidates.Add(new Candidate { Id = EmployerUserId, FullName = "NTD kiêm ứng viên" });
        _context.SavedJobs.Add(new SavedJob { CandidateId = EmployerUserId, JobId = 4 });
        _context.SaveChanges();

        var dto = await Run(EmployerUserId);

        dto.UserRole.Should().Be("EMPLOYER");
        dto.ActiveJobsCount.Should().Be(2);
        dto.SavedJobsCount.Should().Be(1);
    }

    [Fact]
    public async Task Handle_SuperAdmin_DemToanHeThong()
    {
        AddUser(900, "root@hr.vn", 1);
        _context.SaveChanges();

        var dto = await Run(900, isAdmin: true);

        dto.UserRole.Should().Be("ADMIN");
        dto.TotalCandidatesCount.Should().Be(2);
        dto.TotalEmployersCount.Should().Be(2);
        dto.TotalJobsCount.Should().Be(4);
        dto.TotalCompaniesCount.Should().Be(3);
        dto.VerificationRequestsCount.Should().Be(2); // công ty chưa xác minh
        dto.AppliedJobsCount.Should().Be(0);          // Admin không có hồ sơ ứng viên
    }

    [Fact]
    public async Task Handle_AdminLaNhaTuyenDung_CoSoLieuTuyenDungCuaCongTyMinh()
    {
        // Admin đồng thời là NTD của công ty 2: số liệu tuyển dụng lấy theo công ty của chính họ
        AddUser(901, "admin");
        _context.Employers.Add(new Employer { Id = 30, UserId = 901, CompanyId = OtherCompanyId });
        _context.SaveChanges();

        var dto = await Run(901, isAdmin: true);

        dto.UserRole.Should().Be("ADMIN");
        dto.TotalJobsCount.Should().Be(4);
        dto.ActiveJobsCount.Should().Be(1);
        dto.TotalApplicantsCount.Should().Be(1);
        dto.ShortlistedCount.Should().Be(1);
        dto.HiredCount.Should().Be(0);
    }

    [Fact]
    public async Task Handle_SuperAdminCoHoSoUngVien_CoSoLieuUngVien()
    {
        _context.UserRoles.Add(new UserRole { UserId = OtherCandidateUserId, RoleId = 1 });
        _context.SaveChanges();

        var dto = await Run(OtherCandidateUserId, isAdmin: true);

        dto.UserRole.Should().Be("ADMIN");
        dto.AppliedJobsCount.Should().Be(2);
        dto.InterviewsScheduledCount.Should().Be(1);
        dto.SavedJobsCount.Should().Be(1);
    }

    // RPT-UT-043 [BUG-RPT-01]
    [Fact]
    public async Task Handle_AdminKhongCoHoSoNhaTuyenDung_KhongLaySoLieuCongTySo1()
    {
        AddUser(902, "root2@hr.vn");
        _context.SaveChanges();

        var dto = await Run(902, isAdmin: true);

        dto.UserRole.Should().Be("ADMIN");
        dto.TotalJobsCount.Should().Be(4, "Admin vẫn có số liệu toàn hệ thống");
        dto.ActiveJobsCount.Should().Be(0);
        dto.TotalApplicantsCount.Should().Be(0);
        dto.ShortlistedCount.Should().Be(0);
        dto.HiredCount.Should().Be(0);
    }

    // RPT-UT-044 [BUG-RPT-02]
    [Fact]
    public async Task Handle_IsAdminTheoCurrentUser_LaAdmin()
    {
        // Không có vai trò tên "Super Admin" nhưng ICurrentUserService xác nhận là Admin (vd. vai trò "Admin" cấp 1)
        AddUser(903, "quantri@hr.vn");
        _context.SaveChanges();

        var dto = await Run(903, isAdmin: true);

        dto.UserRole.Should().Be("ADMIN");
        dto.TotalCompaniesCount.Should().Be(3);
    }

    // RPT-UT-045 [BUG-RPT-02]
    [Fact]
    public async Task Handle_UsernameAdminNhungKhongPhaiAdmin_KhongLaAdmin()
    {
        AddUser(904, "admin");
        _context.SaveChanges();

        var dto = await Run(904, isAdmin: false);

        dto.UserRole.Should().Be("CANDIDATE");
        dto.TotalCandidatesCount.Should().Be(0);
        dto.TotalJobsCount.Should().Be(0);
        dto.TotalCompaniesCount.Should().Be(0);
    }

    [Fact]
    public async Task Handle_HoSoDaXoaMem_KhongDuocDem()
    {
        var app = _context.Applications.Single(a => a.JobId == 2 && a.CandidateId == OtherCandidateUserId);
        app.DeletedAt = DateTime.Now;
        _context.SaveChanges();

        var dto = await Run(EmployerUserId);

        dto.TotalApplicantsCount.Should().Be(3);
        dto.HiredCount.Should().Be(0);
    }

    // RPT-UT-046
    [Fact]
    public async Task Handle_TinDaXoaMem_KhongTinhVaoTinDangHoatDong()
    {
        _context.Jobs.Add(new Job
        {
            Id = 5, CompanyId = CompanyId, EmployerId = 10, Title = "Job 5 đã xoá", Status = JobStatus.PUBLISHED,
            ExpiredAt = DateTime.Today.AddDays(30), DeletedAt = DateTime.Now
        });
        _context.SaveChanges();

        var employerDto = await Run(EmployerUserId);
        employerDto.ActiveJobsCount.Should().Be(2);

        AddUser(905, "root2@hr.vn", 1);
        _context.SaveChanges();
        var adminDto = await Run(905, isAdmin: true);
        adminDto.TotalJobsCount.Should().Be(4);
    }
}
