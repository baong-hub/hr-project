using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.Jobs;
using HR.Application.Jobs.Dtos;
using HR.Application.Jobs.Queries.GetFraudModerationDashboard;
using HR.Application.Jobs.Queries.GetJobFacets;
using HR.Application.Jobs.Queries.GetJobs;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Jobs;

/// <summary>
/// Kiểm thử các truy vấn tin tuyển dụng: chi tiết tin, danh sách (phân quyền / sắp xếp / phân trang / cache),
/// bộ đếm facet và dashboard kiểm duyệt gian lận.
/// </summary>
public class JobQueriesCoverageTests : IDisposable
{
    private const int CompanyId = 1;        // công ty đã xác minh
    private const int OtherCompanyId = 2;   // công ty chưa xác minh
    private const int EmployerUserId = 100;
    private const int OtherEmployerUserId = 200;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly ICacheService _cache = Substitute.For<ICacheService>();

    public JobQueriesCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        _context.Companies.Add(new Company { Id = CompanyId, Code = "C1", Name = "Tech Corp", LogoUrl = "logo1.png", IsVerified = true });
        _context.Companies.Add(new Company { Id = OtherCompanyId, Code = "C2", Name = "Other Corp", IsVerified = false });
        _context.Users.Add(new User { Id = EmployerUserId, Username = "ntd1@tech.vn", Email = "ntd1@tech.vn" });
        _context.Users.Add(new User { Id = OtherEmployerUserId, Username = "ntd2@other.vn", Email = "ntd2@other.vn" });
        _context.Employers.Add(new Employer { Id = 10, UserId = EmployerUserId, CompanyId = CompanyId });
        _context.Employers.Add(new Employer { Id = 20, UserId = OtherEmployerUserId, CompanyId = OtherCompanyId });
        _context.Roles.Add(new Role { Id = 1, Name = "Super Admin" });
        _context.Roles.Add(new Role { Id = 2, Name = "Nhà tuyển dụng" });
        _context.Roles.Add(new Role { Id = 3, Name = "Ứng viên" });
        _context.UserRoles.Add(new UserRole { UserId = EmployerUserId, RoleId = 2 });
        _context.UserRoles.Add(new UserRole { UserId = OtherEmployerUserId, RoleId = 2 });
        _context.SaveChanges();

        _cache.GetAsync<PagedResult<JobDto>>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((PagedResult<JobDto>?)null);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    // ===== Helpers =====

    private void LoginAs(int userId, bool isAdmin = false)
    {
        _currentUser.UserId.Returns(userId);
        _currentUser.IsAdmin.Returns(isAdmin);
    }

    private int AddUserWithRole(int userId, string? roleName, string username = "user@mail.vn")
    {
        _context.Users.Add(new User { Id = userId, Username = username, Email = username });
        if (roleName != null)
        {
            var roleId = _context.Roles.Single(r => r.Name == roleName).Id;
            _context.UserRoles.Add(new UserRole { UserId = userId, RoleId = roleId });
        }
        _context.SaveChanges();
        return userId;
    }

    private Job AddJob(int id, JobStatus status = JobStatus.PUBLISHED, int companyId = CompanyId, Action<Job>? configure = null)
    {
        var job = new Job
        {
            Id = id,
            CompanyId = companyId,
            EmployerId = companyId == CompanyId ? 10 : 20,
            Title = $"Job {id}",
            Description = "Mô tả",
            Requirements = "Yêu cầu",
            City = "Hà Nội",
            Status = status,
            ExpiredAt = DateTime.Today.AddDays(30),
            CreatedAt = DateTime.Now.AddDays(-id)
        };
        configure?.Invoke(job);
        _context.Jobs.Add(job);
        _context.SaveChanges();
        return job;
    }

    // ==================== GetJobById ====================

    private GetJobByIdQueryHandler ByIdHandler() => new(_context, _currentUser);

    [Fact]
    public async Task GetById_TinKhongTonTai_TraNull()
    {
        LoginAs(0);

        (await ByIdHandler().Handle(new GetJobByIdQuery(404), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task GetById_TinDaXoaMem_TraNull()
    {
        AddJob(1, configure: j => j.DeletedAt = DateTime.Now);
        LoginAs(0, isAdmin: true);

        (await ByIdHandler().Handle(new GetJobByIdQuery(1), CancellationToken.None)).Should().BeNull();
    }

    [Theory]
    [InlineData(JobStatus.PUBLISHED)]
    [InlineData(JobStatus.EXPIRED)]
    [InlineData(JobStatus.CLOSED)]
    public async Task GetById_TinCongKhaiNguoiXemKhach_AnDuLieuKiemDuyet(JobStatus status)
    {
        AddJob(1, status, configure: j =>
        {
            j.RiskScore = 60;
            j.FraudWarningFlags = "SALARY_TOO_HIGH";
            j.ModerationStatus = "FLAGGED_RISK";
            j.ProvinceCode = "ha-noi";
            j.Department = "IT";
            j.Openings = 4;
            j.HiredCount = 1;
            j.WorkMode = WorkMode.REMOTE;
            j.SalaryType = SalaryType.RANGE;
        });
        LoginAs(0);

        var dto = await ByIdHandler().Handle(new GetJobByIdQuery(1), CancellationToken.None);

        dto.Should().NotBeNull();
        dto!.Id.Should().Be(1);
        dto.Status.Should().Be(status.ToString());
        dto.CompanyName.Should().Be("Tech Corp");
        dto.CompanyLogoUrl.Should().Be("logo1.png");
        dto.CompanyId.Should().Be(CompanyId);
        dto.EmployerId.Should().Be(10);
        dto.RiskScore.Should().Be(0);
        dto.FraudWarningFlags.Should().BeNull();
        dto.ModerationStatus.Should().Be("APPROVED");
        dto.Department.Should().Be("IT");
        dto.Openings.Should().Be(4);
        dto.HiredCount.Should().Be(1);
        dto.WorkMode.Should().Be("REMOTE");
        dto.SalaryType.Should().Be("RANGE");
    }

    [Theory]
    [InlineData(JobStatus.DRAFT)]
    [InlineData(JobStatus.PENDING_REVIEW)]
    [InlineData(JobStatus.REJECTED)]
    [InlineData(JobStatus.PAUSED)]
    public async Task GetById_TinChuaCongKhaiNguoiXemKhach_TraNull(JobStatus status)
    {
        AddJob(1, status);
        LoginAs(0);

        (await ByIdHandler().Handle(new GetJobByIdQuery(1), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task GetById_TinNhapNhaTuyenDungCongTyKhac_TraNull()
    {
        AddJob(1, JobStatus.DRAFT);
        LoginAs(OtherEmployerUserId);

        (await ByIdHandler().Handle(new GetJobByIdQuery(1), CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task GetById_TinNhapNhaTuyenDungCuaCongTy_ThayDuLieuKiemDuyet()
    {
        AddJob(1, JobStatus.REJECTED, configure: j =>
        {
            j.RiskScore = 85;
            j.FraudWarningFlags = "PHONE_IN_DESCRIPTION";
            j.ModerationStatus = "REJECTED_FRAUD";
        });
        LoginAs(EmployerUserId);

        var dto = await ByIdHandler().Handle(new GetJobByIdQuery(1), CancellationToken.None);

        dto!.RiskScore.Should().Be(85);
        dto.FraudWarningFlags.Should().Be("PHONE_IN_DESCRIPTION");
        dto.ModerationStatus.Should().Be("REJECTED_FRAUD");
    }

    [Fact]
    public async Task GetById_AdminXemTinChoDuyet_ThayDuLieuKiemDuyet()
    {
        AddJob(1, JobStatus.PENDING_REVIEW, configure: j => j.RiskScore = 42);
        LoginAs(999, isAdmin: true);

        var dto = await ByIdHandler().Handle(new GetJobByIdQuery(1), CancellationToken.None);

        dto!.RiskScore.Should().Be(42);
    }

    [Theory]
    [InlineData(true, null, true)]     // nổi bật không thời hạn
    [InlineData(true, 3, true)]        // còn hạn
    [InlineData(true, -1, false)]      // đã hết hạn nổi bật
    [InlineData(false, 3, false)]
    public async Task GetById_CoNoiBatVaKhan_TinhTheoThoiHan(bool flag, int? untilDays, bool expected)
    {
        DateTime? until = untilDays.HasValue ? DateTime.Now.AddDays(untilDays.Value) : null;
        AddJob(1, configure: j =>
        {
            j.IsFeatured = flag;
            j.FeaturedUntil = until;
            j.IsUrgent = flag;
            j.UrgentUntil = until;
        });
        LoginAs(0);

        var dto = await ByIdHandler().Handle(new GetJobByIdQuery(1), CancellationToken.None);

        dto!.IsFeatured.Should().Be(expected);
        dto.IsUrgent.Should().Be(expected);
        dto.FeaturedUntil.Should().Be(until);
        dto.UrgentUntil.Should().Be(until);
    }

    // ==================== GetJobs ====================

    private GetJobsQueryHandler JobsHandler() => new(_context, _currentUser, _cache);

    /// <summary>
    /// Bộ tin chuẩn: 1, 2, 6 là tin công khai còn hạn; 3 đã quá hạn nộp; 4 nháp; 5 chờ duyệt; 7 đã xoá mềm.
    /// </summary>
    private void SeedJobList()
    {
        AddJob(1, configure: j =>
        {
            j.Title = "Backend Developer";
            j.CreatedAt = DateTime.Now.AddDays(-5);
            j.ExpiredAt = DateTime.Today.AddDays(10);
            j.SalaryFrom = 15_000_000;
            j.SalaryTo = 20_000_000;
            j.IsFeatured = true;
            j.FeaturedUntil = DateTime.Now.AddDays(-1); // nổi bật đã hết hạn
            j.ProvinceCode = "ha-noi";
            j.CategoryCode = "cong-nghe-thong-tin";
        });
        AddJob(2, companyId: OtherCompanyId, configure: j =>
        {
            j.Title = "Tester";
            j.Description = "Làm việc cùng developer";
            j.CreatedAt = DateTime.Now.AddDays(-1);
            j.ExpiredAt = DateTime.Today.AddDays(30);
            j.SalaryFrom = 30_000_000;
            j.SalaryTo = 40_000_000;
            j.IsFeatured = true;
            j.FeaturedUntil = DateTime.Now.AddDays(5);
        });
        AddJob(6, companyId: OtherCompanyId, configure: j =>
        {
            j.Title = "Frontend Developer";
            j.CreatedAt = DateTime.Now.AddDays(-3);
            j.ExpiredAt = DateTime.Today.AddDays(5);
            j.IsUrgent = true;
        });
        AddJob(3, configure: j => j.ExpiredAt = DateTime.Today.AddDays(-1));
        AddJob(4, JobStatus.DRAFT);
        AddJob(5, JobStatus.PENDING_REVIEW, OtherCompanyId);
        AddJob(7, configure: j => j.DeletedAt = DateTime.Now);
    }

    private static int[] Ids(PagedResult<JobDto> result) => result.Items.Select(i => i.Id).ToArray();

    [Fact]
    public async Task GetJobs_KhachVangLai_ChiThayTinCongKhaiConHanVaGhiCache()
    {
        SeedJobList();
        LoginAs(0);

        var result = await JobsHandler().Handle(new GetJobsQuery(), CancellationToken.None);

        Ids(result).Should().Equal(2, 6, 1); // mặc định "newest"
        result.Meta.Total.Should().Be(3);
        result.Meta.Page.Should().Be(1);
        result.Meta.PageSize.Should().Be(10);
        await _cache.Received(1).SetAsync(
            Arg.Is<string>(k => k.StartsWith("jobs:public:")), Arg.Is(result), Arg.Is<TimeSpan?>(TimeSpan.FromMinutes(2)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetJobs_KhachVangLai_AnhXaDayDuDto()
    {
        SeedJobList();
        LoginAs(0);

        var result = await JobsHandler().Handle(new GetJobsQuery(), CancellationToken.None);

        var job1 = result.Items.Single(i => i.Id == 1);
        job1.CompanyName.Should().Be("Tech Corp");
        job1.CompanyLogoUrl.Should().Be("logo1.png");
        job1.Title.Should().Be("Backend Developer");
        job1.IsFeatured.Should().BeFalse(); // hết hạn nổi bật
        job1.ProvinceCode.Should().Be("ha-noi");
        job1.CategoryCode.Should().Be("cong-nghe-thong-tin");
        job1.Status.Should().Be("PUBLISHED");
        result.Items.Single(i => i.Id == 2).IsFeatured.Should().BeTrue();
        result.Items.Single(i => i.Id == 6).IsUrgent.Should().BeTrue();
    }

    [Fact]
    public async Task GetJobs_CacheCoSan_TraKetQuaCacheKhongGhiLai()
    {
        var cached = new PagedResult<JobDto> { Meta = new PagingMeta { Page = 1, PageSize = 10, Total = 99 } };
        _cache.GetAsync<PagedResult<JobDto>>(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(cached);
        SeedJobList();
        LoginAs(0);

        var result = await JobsHandler().Handle(new GetJobsQuery(), CancellationToken.None);

        result.Should().BeSameAs(cached);
        await _cache.DidNotReceiveWithAnyArgs().SetAsync<PagedResult<JobDto>>(default!, default!, default, default);
    }

    [Fact]
    public async Task GetJobs_KhoaCache_KhacNhauTheoBoLoc()
    {
        LoginAs(0);

        await JobsHandler().Handle(new GetJobsQuery(Salary: "10m-20m"), CancellationToken.None);
        await JobsHandler().Handle(new GetJobsQuery(Salary: "above-50m"), CancellationToken.None);

        var keys = _cache.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(ICacheService.GetAsync))
            .Select(c => (string)c.GetArguments()[0]!)
            .ToList();
        keys.Should().HaveCount(2);
        keys.Distinct().Should().HaveCount(2);
    }

    [Theory]
    [InlineData("newest", new[] { 2, 6, 1 })]
    [InlineData(null, new[] { 2, 6, 1 })]
    [InlineData("deadline_asc", new[] { 6, 1, 2 })]
    [InlineData("deadline", new[] { 6, 1, 2 })]
    [InlineData("salary_desc", new[] { 2, 1, 6 })]
    [InlineData("salary", new[] { 2, 1, 6 })]
    [InlineData("urgent", new[] { 6, 1, 2 })]
    [InlineData(" FEATURED ", new[] { 2, 1, 6 })] // nổi bật còn hạn -> công ty đã xác minh -> lương
    [InlineData("relevance", new[] { 2, 6, 1 })]  // không có từ khoá -> như newest
    [InlineData("khac", new[] { 2, 6, 1 })]       // mặc định: nổi bật -> khẩn -> ưu tiên -> mới nhất
    public async Task GetJobs_SapXep_DungThuTu(string? sort, int[] expected)
    {
        SeedJobList();
        LoginAs(0);

        var result = await JobsHandler().Handle(new GetJobsQuery(Sort: sort), CancellationToken.None);

        Ids(result).Should().Equal(expected);
    }

    [Fact]
    public async Task GetJobs_SapXepMacDinh_UuTienTheoPriorityOrder()
    {
        AddJob(1, configure: j => { j.PriorityOrder = 0; j.CreatedAt = DateTime.Now.AddDays(-1); });
        AddJob(2, configure: j => { j.PriorityOrder = 50; j.CreatedAt = DateTime.Now.AddDays(-9); });
        AddJob(3, configure: j => { j.IsUrgent = true; j.UrgentUntil = DateTime.Now.AddDays(-1); j.CreatedAt = DateTime.Now.AddDays(-2); });
        LoginAs(0);

        var result = await JobsHandler().Handle(new GetJobsQuery(Sort: "priority"), CancellationToken.None);

        Ids(result).Should().Equal(2, 1, 3);
    }

    [Fact]
    public async Task GetJobs_SapXepLienQuanCoTuKhoa_TieuDeKhopLenTruoc()
    {
        SeedJobList();
        LoginAs(0);

        var result = await JobsHandler().Handle(new GetJobsQuery(Search: "developer", Sort: "relevance"), CancellationToken.None);

        Ids(result).Should().Equal(6, 1, 2); // 2 chỉ khớp ở mô tả nên xếp sau
    }

    [Fact]
    public async Task GetJobs_TimBangThamSoQ_KhiKhongCoSearch()
    {
        SeedJobList();
        LoginAs(0);

        var result = await JobsHandler().Handle(new GetJobsQuery(Q: "frontend"), CancellationToken.None);

        Ids(result).Should().Equal(6);
    }

    [Fact]
    public async Task GetJobs_LocTheoCongTy_ChiTinCuaCongTyDo()
    {
        SeedJobList();
        LoginAs(0);

        var result = await JobsHandler().Handle(new GetJobsQuery(CompanyId: OtherCompanyId), CancellationToken.None);

        Ids(result).Should().Equal(2, 6);
    }

    [Theory]
    [InlineData(2, 2, new[] { 1 }, 2)]
    [InlineData(0, 0, new[] { 2, 6, 1 }, 10)]   // page/pageSize không hợp lệ -> 1/10
    [InlineData(-3, 500, new[] { 2, 6, 1 }, 200)] // pageSize bị chặn ở 200
    public async Task GetJobs_PhanTrang_ChuanHoaThamSo(int page, int pageSize, int[] expected, int expectedPageSize)
    {
        SeedJobList();
        LoginAs(0);

        var result = await JobsHandler().Handle(new GetJobsQuery(Page: page, PageSize: pageSize), CancellationToken.None);

        Ids(result).Should().Equal(expected);
        result.Meta.PageSize.Should().Be(expectedPageSize);
        result.Meta.Page.Should().Be(page > 0 ? page : 1);
        result.Meta.Total.Should().Be(3);
    }

    [Fact]
    public async Task GetJobs_SuperAdmin_ThayMoiTinChuaXoaVaKhongDungCache()
    {
        SeedJobList();
        LoginAs(AddUserWithRole(900, "Super Admin"), isAdmin: true);

        var result = await JobsHandler().Handle(new GetJobsQuery(), CancellationToken.None);

        Ids(result).Should().BeEquivalentTo(new[] { 1, 2, 3, 4, 5, 6 });
        await _cache.DidNotReceiveWithAnyArgs().GetAsync<PagedResult<JobDto>>(default!, default);
        await _cache.DidNotReceiveWithAnyArgs().SetAsync<PagedResult<JobDto>>(default!, default!, default, default);
    }

    [Fact]
    public async Task GetJobs_UsernameAdminNhungKhongPhaiAdmin_ChiThayBangTinCongKhai()
    {
        SeedJobList();
        LoginAs(AddUserWithRole(901, null, username: "admin"), isAdmin: false);

        var result = await JobsHandler().Handle(new GetJobsQuery(Status: "draft"), CancellationToken.None);

        Ids(result).Should().Equal(2, 6, 1);
    }

    [Fact]
    public async Task GetJobs_IsAdminKhongCoVaiTroTenSuperAdmin_ThayMoiTin()
    {
        SeedJobList();
        LoginAs(AddUserWithRole(902, "Ứng viên", username: "mod@tech.vn"), isAdmin: true);

        var result = await JobsHandler().Handle(new GetJobsQuery(), CancellationToken.None);

        Ids(result).Should().BeEquivalentTo(new[] { 1, 2, 3, 4, 5, 6 });
        await _cache.DidNotReceiveWithAnyArgs().GetAsync<PagedResult<JobDto>>(default!, default);
    }

    [Theory]
    [InlineData("PENDING_REVIEW", new[] { 5 })]
    [InlineData("xyz", new[] { 1, 2, 3, 4, 5, 6 })] // trạng thái không hợp lệ -> bỏ qua bộ lọc
    [InlineData(" ", new[] { 1, 2, 3, 4, 5, 6 })]
    public async Task GetJobs_SuperAdminLocTrangThai_DungKetQua(string status, int[] expected)
    {
        SeedJobList();
        LoginAs(AddUserWithRole(900, "Super Admin"), isAdmin: true);

        var result = await JobsHandler().Handle(new GetJobsQuery(Status: status), CancellationToken.None);

        Ids(result).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task GetJobs_SuperAdminXemDangPublic_ChiThayBangTinCongKhai()
    {
        SeedJobList();
        LoginAs(AddUserWithRole(900, "Super Admin"), isAdmin: true);

        var result = await JobsHandler().Handle(new GetJobsQuery(View: " Public ", Status: "DRAFT"), CancellationToken.None);

        Ids(result).Should().Equal(2, 6, 1);
        await _cache.Received(1).SetAsync(Arg.Any<string>(), Arg.Any<PagedResult<JobDto>>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetJobs_NhaTuyenDung_ThayMoiTinCuaCongTyMinh()
    {
        SeedJobList();
        LoginAs(EmployerUserId);

        var result = await JobsHandler().Handle(new GetJobsQuery(), CancellationToken.None);

        Ids(result).Should().BeEquivalentTo(new[] { 1, 3, 4 });
        await _cache.DidNotReceiveWithAnyArgs().GetAsync<PagedResult<JobDto>>(default!, default);
    }

    [Theory]
    [InlineData("published", new[] { 1, 3 })]
    [InlineData("draft", new[] { 4 })]
    [InlineData("khong-hop-le", new[] { 1, 3, 4 })]
    public async Task GetJobs_NhaTuyenDungLocTrangThai_DungKetQua(string status, int[] expected)
    {
        SeedJobList();
        LoginAs(EmployerUserId);

        var result = await JobsHandler().Handle(new GetJobsQuery(Status: status), CancellationToken.None);

        Ids(result).Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task GetJobs_VaiTroNhaTuyenDungNhungChuaCoHoSo_DanhSachRong()
    {
        SeedJobList();
        LoginAs(AddUserWithRole(902, "Nhà tuyển dụng"));

        var result = await JobsHandler().Handle(new GetJobsQuery(), CancellationToken.None);

        result.Items.Should().BeEmpty();
        result.Meta.Total.Should().Be(0);
    }

    [Theory]
    [InlineData("JOB-0004", 4)]
    [InlineData("job3", 3)]
    [InlineData("#5", 5)]
    [InlineData(" 6 ", 6)]
    public async Task GetJobs_AdminTimTheoMaTin_TraDungTin(string code, int expectedId)
    {
        SeedJobList();
        LoginAs(AddUserWithRole(900, "Super Admin"), isAdmin: true);

        var result = await JobsHandler().Handle(new GetJobsQuery(Search: code), CancellationToken.None);

        Ids(result).Should().Equal(expectedId);
    }

    [Fact]
    public async Task GetJobs_NhaTuyenDungTimMaTinCongTyKhac_KhongThay()
    {
        SeedJobList();
        LoginAs(EmployerUserId);

        var result = await JobsHandler().Handle(new GetJobsQuery(Q: "JOB-0005"), CancellationToken.None);

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetJobs_AdminTimChuoiKhongPhaiMaTin_TimTheoTuKhoa()
    {
        SeedJobList();
        LoginAs(AddUserWithRole(900, "Super Admin"), isAdmin: true);

        var result = await JobsHandler().Handle(new GetJobsQuery(Search: "JOB-abc"), CancellationToken.None);

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetJobs_KhachTimTheoMaTin_KhongDuocHieuLaMaTin()
    {
        // Trang công khai: "JOB-0001" là từ khoá thường, không lọc theo Id
        SeedJobList();
        LoginAs(0);

        var result = await JobsHandler().Handle(new GetJobsQuery(Search: "JOB-0001"), CancellationToken.None);

        result.Items.Should().BeEmpty();
    }

    // ==================== GetJobFacets ====================

    private void SeedFacetJobs()
    {
        AddJob(1, configure: j =>
        {
            j.ProvinceCode = "HN"; j.CategoryCode = "IT"; j.WorkMode = WorkMode.ONSITE;
            j.EmploymentType = "Full-time"; j.ExperienceLevel = "Junior";
            j.SalaryFrom = 8_000_000; j.SalaryTo = 10_000_000; j.SalaryType = SalaryType.RANGE;
        });
        AddJob(2, configure: j =>
        {
            j.ProvinceCode = "ha-noi"; j.CategoryCode = "cong-nghe-thong-tin"; j.WorkMode = WorkMode.REMOTE;
            j.EmploymentType = "Part-time"; j.ExperienceLevel = "Senior"; j.ExperienceYearsMin = 5;
            j.SalaryFrom = 50_000_000; j.SalaryTo = 60_000_000; j.SalaryType = SalaryType.RANGE;
        });
        AddJob(3, configure: j =>
        {
            j.ProvinceCode = "HCM"; j.City = "Hồ Chí Minh"; j.CategoryCode = "SALES"; j.WorkMode = WorkMode.HYBRID;
            j.EmploymentType = "Internship"; j.ExperienceLevel = "Intern";
        });
        AddJob(4, configure: j =>
        {
            j.City = "Đà Nẵng"; j.WorkMode = WorkMode.ONSITE; j.EmploymentType = "Contract"; j.ExperienceLevel = "Manager";
            j.SalaryFrom = 25_000_000; j.SalaryTo = 30_000_000; j.SalaryType = SalaryType.FIXED;
        });
        // Không được đếm: nháp, quá hạn, đã xoá
        AddJob(5, JobStatus.DRAFT, configure: j => j.ProvinceCode = "ha-noi");
        AddJob(6, configure: j => { j.ProvinceCode = "ha-noi"; j.ExpiredAt = DateTime.Today.AddDays(-1); });
        AddJob(7, configure: j => { j.ProvinceCode = "ha-noi"; j.DeletedAt = DateTime.Now; });
    }

    [Fact]
    public async Task Facets_KhongLoc_DemDungVaGopMaCu()
    {
        SeedFacetJobs();

        var facets = await new GetJobFacetsQueryHandler(_context).Handle(new GetJobFacetsQuery(), CancellationToken.None);

        facets.TotalJobs.Should().Be(4);
        facets.Provinces.Should().BeEquivalentTo(new Dictionary<string, int> { ["ha-noi"] = 2, ["ho-chi-minh"] = 1 });
        facets.Categories.Should().BeEquivalentTo(new Dictionary<string, int> { ["cong-nghe-thong-tin"] = 2, ["kinh-doanh-ban-hang"] = 1 });
        facets.WorkModes.Should().BeEquivalentTo(new Dictionary<string, int> { ["on-site"] = 2, ["remote"] = 1, ["hybrid"] = 1 });
        facets.EmploymentTypes.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["full-time"] = 1, ["part-time"] = 1, ["contract"] = 1, ["internship"] = 1
        });
        facets.ExperienceLevels.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["intern"] = 1, ["fresher"] = 0, ["junior"] = 1, ["middle"] = 0, ["senior"] = 1, ["lead"] = 0, ["manager"] = 1
        });
        facets.SalaryRanges.Should().BeEquivalentTo(new Dictionary<string, int>
        {
            ["under-10m"] = 1, ["10m-20m"] = 1, ["20m-35m"] = 1, ["35m-50m"] = 1, ["above-50m"] = 1, ["negotiable"] = 1
        });
    }

    [Fact]
    public async Task Facets_CoBoLocCheDoLamViec_DemTrenTapDaLoc()
    {
        SeedFacetJobs();

        var facets = await new GetJobFacetsQueryHandler(_context).Handle(new GetJobFacetsQuery(WorkMode: "remote"), CancellationToken.None);

        facets.TotalJobs.Should().Be(1);
        facets.Provinces.Should().BeEquivalentTo(new Dictionary<string, int> { ["ha-noi"] = 1 });
        facets.WorkModes.Should().BeEquivalentTo(new Dictionary<string, int> { ["remote"] = 1 });
        facets.EmploymentTypes["part-time"].Should().Be(1);
        facets.EmploymentTypes["full-time"].Should().Be(0);
        facets.SalaryRanges["above-50m"].Should().Be(1);
    }

    [Fact]
    public async Task Facets_LocTheoTinh_NhanCaMaCuVaMaChuan()
    {
        SeedFacetJobs();

        var facets = await new GetJobFacetsQueryHandler(_context).Handle(new GetJobFacetsQuery(Province: "ha-noi"), CancellationToken.None);

        facets.TotalJobs.Should().Be(2);
        facets.Categories.Should().BeEquivalentTo(new Dictionary<string, int> { ["cong-nghe-thong-tin"] = 2 });
    }

    [Fact]
    public async Task Facets_KhongCoTin_TraSoDemRong()
    {
        var facets = await new GetJobFacetsQueryHandler(_context).Handle(new GetJobFacetsQuery(), CancellationToken.None);

        facets.TotalJobs.Should().Be(0);
        facets.Provinces.Should().BeEmpty();
        facets.Categories.Should().BeEmpty();
        facets.WorkModes.Should().BeEmpty();
        facets.EmploymentTypes.Values.Should().OnlyContain(v => v == 0);
        facets.ExperienceLevels.Values.Should().OnlyContain(v => v == 0);
        facets.SalaryRanges.Keys.Should().BeEquivalentTo(new[] { "under-10m", "10m-20m", "20m-35m", "35m-50m", "above-50m", "negotiable" });
    }

    // ==================== GetFraudModerationDashboard ====================

    private void AddReporter(int id, string fullName)
    {
        _context.Users.Add(new User { Id = id, Email = $"u{id}@mail.vn", FullName = $"User {id}" });
        _context.Candidates.Add(new Candidate { Id = id, FullName = fullName });
        _context.SaveChanges();
    }

    [Fact]
    public async Task FraudDashboard_KhongCoDuLieu_TraToanSo0()
    {
        var dto = await new GetFraudModerationDashboardQueryHandler(_context).Handle(new GetFraudModerationDashboardQuery(), CancellationToken.None);

        dto.TotalJobsCount.Should().Be(0);
        dto.FlaggedRiskJobsCount.Should().Be(0);
        dto.PendingReviewJobsCount.Should().Be(0);
        dto.CleanJobsCount.Should().Be(0);
        dto.PendingViolationReportsCount.Should().Be(0);
        dto.ResolvedViolationReportsCount.Should().Be(0);
        dto.FlaggedJobs.Should().BeEmpty();
        dto.RecentViolationReports.Should().BeEmpty();
    }

    [Fact]
    public async Task FraudDashboard_DemTinTheoMucRuiRoVaTrangThai()
    {
        AddJob(1, configure: j => j.RiskScore = 10);                                    // sạch
        AddJob(2, configure: j => j.RiskScore = 45);                                    // rủi ro (>= 40)
        AddJob(3, configure: j => { j.RiskScore = 0; j.ModerationStatus = "FLAGGED_RISK"; });
        AddJob(4, JobStatus.PENDING_REVIEW, configure: j => j.RiskScore = 35);          // chờ duyệt, vào danh sách (>= 30)
        AddJob(5, JobStatus.REJECTED, configure: j => { j.RiskScore = 5; j.ModerationStatus = "PENDING_REVIEW"; });
        AddJob(6, configure: j => { j.RiskScore = 90; j.DeletedAt = DateTime.Now; });  // đã xoá: bỏ qua

        var dto = await new GetFraudModerationDashboardQueryHandler(_context).Handle(new GetFraudModerationDashboardQuery(), CancellationToken.None);

        dto.TotalJobsCount.Should().Be(5);
        dto.FlaggedRiskJobsCount.Should().Be(2);
        dto.PendingReviewJobsCount.Should().Be(2);
        dto.CleanJobsCount.Should().Be(3);
        dto.FlaggedJobs.Select(j => j.Id).Should().Equal(2, 4, 5, 3); // điểm rủi ro giảm dần

        var flagged = dto.FlaggedJobs.First();
        flagged.CompanyName.Should().Be("Tech Corp");
        flagged.RiskScore.Should().Be(45);          // Admin thấy điểm rủi ro thật
        flagged.ModerationStatus.Should().Be("APPROVED");
    }

    [Fact]
    public async Task FraudDashboard_CungDiemRuiRo_TinMoiHonLenTruocVaToiDa30()
    {
        for (var i = 1; i <= 32; i++)
        {
            var created = DateTime.Now.AddHours(-i);
            AddJob(i, configure: j =>
            {
                j.RiskScore = 50;
                j.CreatedAt = created;
                j.IsFeatured = i <= 2;
                j.FeaturedUntil = i == 2 ? DateTime.Now.AddDays(-1) : null;           // tin 2: nổi bật đã hết hạn
                j.IsUrgent = i <= 2;
                j.UrgentUntil = i == 1 ? DateTime.Now.AddDays(-1) : DateTime.Now.AddDays(2); // tin 1: khẩn đã hết hạn
            });
        }

        var dto = await new GetFraudModerationDashboardQueryHandler(_context).Handle(new GetFraudModerationDashboardQuery(), CancellationToken.None);

        dto.FlaggedJobs.Should().HaveCount(30);
        dto.FlaggedJobs.Select(j => j.Id).Should().Equal(Enumerable.Range(1, 30));
        dto.FlaggedJobs[0].IsFeatured.Should().BeTrue();
        dto.FlaggedJobs[0].IsUrgent.Should().BeFalse();
        dto.FlaggedJobs[1].IsFeatured.Should().BeFalse();
        dto.FlaggedJobs[1].IsUrgent.Should().BeTrue();
        dto.FlaggedJobs[2].IsUrgent.Should().BeFalse();
        dto.CleanJobsCount.Should().Be(0);
    }

    [Fact]
    public async Task FraudDashboard_BaoCaoViPham_DemTheoTrangThaiVaLay20MoiNhat()
    {
        AddReporter(500, "Nguyễn Văn A");
        for (var i = 1; i <= 22; i++)
        {
            _context.ViolationReports.Add(new ViolationReport
            {
                Id = i,
                ReporterId = 500,
                TargetType = i % 2 == 0 ? ViolationTargetType.COMPANY : ViolationTargetType.JOB,
                TargetId = 1000 + i,
                Reason = $"Lý do {i}",
                Description = "Chi tiết",
                Status = i <= 3 ? ViolationStatus.RESOLVED : ViolationStatus.PENDING,
                Resolution = i <= 3 ? "Đã xử lý" : null,
                ResolvedById = i <= 3 ? 999 : null,
                CreatedAt = DateTime.Now.AddMinutes(-i)
            });
        }
        _context.ViolationReports.Add(new ViolationReport
        {
            Id = 99, ReporterId = 500, TargetId = 1, Reason = "Đã xoá", DeletedAt = DateTime.Now, CreatedAt = DateTime.Now
        });
        _context.SaveChanges();

        var dto = await new GetFraudModerationDashboardQueryHandler(_context).Handle(new GetFraudModerationDashboardQuery(), CancellationToken.None);

        dto.PendingViolationReportsCount.Should().Be(19);
        dto.ResolvedViolationReportsCount.Should().Be(3);
        dto.RecentViolationReports.Should().HaveCount(20);
        dto.RecentViolationReports.Select(r => r.Id).Should().Equal(Enumerable.Range(1, 20));

        var first = dto.RecentViolationReports[0];
        first.ReporterId.Should().Be(500);
        first.ReporterName.Should().Be("Nguyễn Văn A");
        first.TargetType.Should().Be(ViolationTargetType.JOB);
        first.TargetId.Should().Be(1001);
        first.TargetTitle.Should().Be("Mục ID #1001 (JOB)");
        first.Reason.Should().Be("Lý do 1");
        first.Description.Should().Be("Chi tiết");
        first.Status.Should().Be(ViolationStatus.RESOLVED);
        first.Resolution.Should().Be("Đã xử lý");
        first.ResolvedById.Should().Be(999);
    }

    // JOB-UT-136 [BUG-JOB-06] Tên ứng viên rỗng/khoảng trắng -> lùi về tên tài khoản rồi "Ứng viên ẩn danh"
    [Theory]
    [InlineData("", "Nguyễn A", "Nguyễn A")]
    [InlineData("", "", "Ứng viên ẩn danh")]
    [InlineData("  ", "Nguyễn A", "Nguyễn A")]
    [InlineData("  ", "  ", "Ứng viên ẩn danh")]
    [InlineData("", null, "Ứng viên ẩn danh")]
    [InlineData("Trần B", "Nguyễn A", "Trần B")]
    public async Task FraudDashboard_TenUngVienRong_DungTenTaiKhoanHoacAnDanh(string candidateName, string? userName, string expected)
    {
        _context.Users.Add(new User { Id = 600, Email = "u600@mail.vn", FullName = userName });
        _context.Candidates.Add(new Candidate { Id = 600, FullName = candidateName });
        _context.ViolationReports.Add(new ViolationReport
        {
            Id = 1, ReporterId = 600, TargetType = ViolationTargetType.JOB, TargetId = 1,
            Reason = "Lừa đảo", Status = ViolationStatus.PENDING, CreatedAt = DateTime.Now
        });
        _context.SaveChanges();

        var dto = await new GetFraudModerationDashboardQueryHandler(_context).Handle(new GetFraudModerationDashboardQuery(), CancellationToken.None);

        dto.RecentViolationReports.Should().ContainSingle().Which.ReporterName.Should().Be(expected);
    }
}
