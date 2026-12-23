using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.ViolationReports.Commands.CreateViolationReport;
using HR.Application.ViolationReports.Commands.ResolveViolationReport;
using HR.Application.ViolationReports.Dtos;
using HR.Application.ViolationReports.Queries.GetViolationReports;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.ViolationReports;

/// <summary>
/// Kiểm thử báo cáo vi phạm: gửi báo cáo, xử lý (ẩn tin / doanh nghiệp) và danh sách cho kiểm duyệt viên.
/// </summary>
public class ViolationReportsCoverageTests : IDisposable
{
    private const int CandidateId = 10, AdminUserId = 1, CompanyId = 5, JobId = 6;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;

    public ViolationReportsCoverageTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new ApplicationDbContext(options);
        _currentUser = Substitute.For<ICurrentUserService>();

        _context.Roles.Add(new Role { Id = 1, Name = "Khác" });
        _context.Users.AddRange(
            new User { Id = AdminUserId, Username = "kiemduyet", Email = "kd@hr.vn", RoleId = 1, FullName = "Kiểm Duyệt" },
            new User { Id = 2, Username = "chi_username", Email = "u@hr.vn", RoleId = 1, FullName = null },
            new User { Id = CandidateId, Username = "uv", Email = "uv@hr.vn", RoleId = 1, FullName = "Tài khoản UV" });
        _context.Candidates.Add(new Candidate { Id = CandidateId, FullName = "Phạm Dũng" });
        _context.Companies.Add(new Company { Id = CompanyId, Name = "Công ty Lừa", IsVerified = true });
        _context.Jobs.Add(new Job { Id = JobId, CompanyId = CompanyId, Title = "Việc nhẹ lương cao", Status = JobStatus.PUBLISHED });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    // ===================== CreateViolationReportCommandHandler =====================

    private Task<ViolationReportDto> Create(ViolationTargetType type, int targetId, string reason, string? description = null)
    {
        var handler = new CreateViolationReportCommandHandler(_context, _currentUser);
        return handler.Handle(new CreateViolationReportCommand(new CreateViolationReportRequest
        {
            TargetType = type, TargetId = targetId, Reason = reason, Description = description
        }), CancellationToken.None);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateViolationReport_LyDoRong_NemInvalidReason(string reason)
    {
        _currentUser.UserId.Returns(CandidateId);

        var act = () => Create(ViolationTargetType.JOB, JobId, reason);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_REASON");
    }

    [Fact]
    public async Task CreateViolationReport_NguoiDungKhongTonTai_NemNotFound()
    {
        _currentUser.UserId.Returns(999);

        var act = () => Create(ViolationTargetType.JOB, JobId, "Lừa đảo");

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("USER_NOT_FOUND");
        (await _context.ViolationReports.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CreateViolationReport_KhongPhaiUngVien_NemForbidden()
    {
        _currentUser.UserId.Returns(AdminUserId);

        var act = () => Create(ViolationTargetType.JOB, JobId, "Lừa đảo");

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("VIOLATION_REPORT_CANDIDATE_ONLY");
        (await _context.ViolationReports.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void ResolveViolationReportValidator_GhiChuQua1000KyTu_CoLoi(int length, bool expectedValid)
    {
        var validator = new ResolveViolationReportValidator();
        var cmd = new ResolveViolationReportCommand(1, new ResolveViolationReportRequest
        {
            Status = ViolationStatus.RESOLVED,
            Resolution = new string('a', length)
        });

        validator.Validate(cmd).IsValid.Should().Be(expectedValid);
    }

    [Theory]
    [InlineData(ViolationTargetType.JOB, "JOB_NOT_FOUND")]
    [InlineData(ViolationTargetType.COMPANY, "COMPANY_NOT_FOUND")]
    public async Task CreateViolationReport_DoiTuongKhongTonTai_NemNotFound(ViolationTargetType type, string code)
    {
        _currentUser.UserId.Returns(CandidateId);

        var act = () => Create(type, 12345, "Lừa đảo");

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be(code);
    }

    [Theory]
    [InlineData(ViolationTargetType.JOB)]
    [InlineData(ViolationTargetType.COMPANY)]
    public async Task CreateViolationReport_DoiTuongDaBiAn_NemNotFound(ViolationTargetType type)
    {
        var job = _context.Jobs.Single();
        job.DeletedAt = DateTime.Now;
        var company = _context.Companies.Single();
        company.DeletedAt = DateTime.Now;
        _context.SaveChanges();
        _currentUser.UserId.Returns(CandidateId);

        var act = () => Create(type, type == ViolationTargetType.JOB ? JobId : CompanyId, "Lừa đảo");

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task CreateViolationReport_BaoCaoCongTy_LuuChoXuLyVaTraTenCongTy()
    {
        _currentUser.UserId.Returns(CandidateId);

        var dto = await Create(ViolationTargetType.COMPANY, CompanyId, "  Thu phí  ", "  Yêu cầu nộp tiền  ");

        dto.Id.Should().BeGreaterThan(0);
        dto.ReporterId.Should().Be(CandidateId);
        dto.ReporterName.Should().Be("Phạm Dũng");
        dto.TargetType.Should().Be(ViolationTargetType.COMPANY);
        dto.TargetId.Should().Be(CompanyId);
        dto.TargetTitle.Should().Be("Công ty Lừa");
        dto.Reason.Should().Be("Thu phí");
        dto.Description.Should().Be("Yêu cầu nộp tiền");
        dto.Status.Should().Be(ViolationStatus.PENDING);

        var saved = await _context.ViolationReports.SingleAsync();
        saved.ReporterId.Should().Be(CandidateId);
        saved.Reason.Should().Be("Thu phí");
        saved.Status.Should().Be(ViolationStatus.PENDING);
    }

    [Fact]
    public async Task CreateViolationReport_KhongCoMoTa_MoTaNull()
    {
        _currentUser.UserId.Returns(CandidateId);

        var dto = await Create(ViolationTargetType.JOB, JobId, "Sai thông tin");

        dto.Description.Should().BeNull();
        dto.TargetTitle.Should().Be("Việc nhẹ lương cao");
    }

    // ===================== ResolveViolationReportCommandHandler =====================

    private ViolationReport AddReport(ViolationTargetType type, int targetId, ViolationStatus status = ViolationStatus.PENDING,
        DateTime? createdAt = null, DateTime? deletedAt = null, int? resolvedById = null, int reporterId = CandidateId)
    {
        var report = new ViolationReport
        {
            ReporterId = reporterId, TargetType = type, TargetId = targetId, Reason = "Lừa đảo", Status = status,
            CreatedAt = createdAt ?? DateTime.Now, DeletedAt = deletedAt, ResolvedById = resolvedById
        };
        _context.ViolationReports.Add(report);
        _context.SaveChanges();
        return report;
    }

    private Task<bool> Resolve(int reportId, ResolveViolationReportRequest request)
    {
        _currentUser.UserId.Returns(AdminUserId);
        return new ResolveViolationReportCommandHandler(_context, _currentUser)
            .Handle(new ResolveViolationReportCommand(reportId, request), CancellationToken.None);
    }

    [Fact]
    public async Task ResolveViolationReport_KhongTonTaiHoacDaXoa_NemNotFound()
    {
        var deleted = AddReport(ViolationTargetType.JOB, JobId, deletedAt: DateTime.Now);

        var actMissing = () => Resolve(999, new ResolveViolationReportRequest());
        var actDeleted = () => Resolve(deleted.Id, new ResolveViolationReportRequest());

        (await actMissing.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("REPORT_NOT_FOUND");
        await actDeleted.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task ResolveViolationReport_KhongAnDoiTuong_ChiCapNhatBaoCao()
    {
        var report = AddReport(ViolationTargetType.JOB, JobId);

        var ok = await Resolve(report.Id, new ResolveViolationReportRequest { Status = ViolationStatus.RESOLVED, Resolution = "  Đã nhắc nhở  " });

        ok.Should().BeTrue();
        var saved = await _context.ViolationReports.AsNoTracking().SingleAsync();
        saved.Status.Should().Be(ViolationStatus.RESOLVED);
        saved.Resolution.Should().Be("Đã nhắc nhở");
        saved.ResolvedById.Should().Be(AdminUserId);
        var job = await _context.Jobs.AsNoTracking().SingleAsync();
        job.Status.Should().Be(JobStatus.PUBLISHED);
        job.DeletedAt.Should().BeNull();
    }

    [Fact]
    public async Task ResolveViolationReport_AnCongTy_BoXacThucVaAnCongTy()
    {
        var report = AddReport(ViolationTargetType.COMPANY, CompanyId);

        await Resolve(report.Id, new ResolveViolationReportRequest { HideTarget = true, Resolution = null! });

        var company = await _context.Companies.IgnoreQueryFilters().AsNoTracking().SingleAsync(c => c.Id == CompanyId);
        company.IsVerified.Should().BeFalse();
        company.DeletedAt.Should().NotBeNull();
        (await _context.ViolationReports.AsNoTracking().SingleAsync()).Resolution.Should().BeNull();
        (await _context.Jobs.AsNoTracking().SingleAsync()).DeletedAt.Should().BeNull();   // tin của công ty không bị đụng tới
    }

    [Theory]
    [InlineData(ViolationTargetType.JOB)]
    [InlineData(ViolationTargetType.COMPANY)]
    public async Task ResolveViolationReport_AnDoiTuongKhongConTonTai_VanXuLyBaoCao(ViolationTargetType type)
    {
        var report = AddReport(type, 4040);

        var ok = await Resolve(report.Id, new ResolveViolationReportRequest { HideTarget = true, Resolution = "Đóng" });

        ok.Should().BeTrue();
        (await _context.ViolationReports.AsNoTracking().SingleAsync()).Status.Should().Be(ViolationStatus.RESOLVED);
        (await _context.Companies.AsNoTracking().SingleAsync()).DeletedAt.Should().BeNull();
        (await _context.Jobs.AsNoTracking().SingleAsync()).DeletedAt.Should().BeNull();
    }

    // ===================== GetViolationReportsQueryHandler =====================

    private Task<HR.Application.Common.Models.PaginatedResult<ViolationReportDto>> List(ViolationStatus? status = null, int page = 1, int pageSize = 20) =>
        new GetViolationReportsQueryHandler(_context).Handle(new GetViolationReportsQuery(status, page, pageSize), CancellationToken.None);

    [Fact]
    public async Task GetViolationReports_DanhSach_MoiNhatTruocVaAnhXaTenDoiTuong()
    {
        var t = new DateTime(2026, 12, 1, 8, 0, 0);
        AddReport(ViolationTargetType.JOB, JobId, createdAt: t);
        AddReport(ViolationTargetType.COMPANY, CompanyId, ViolationStatus.RESOLVED, t.AddHours(1), resolvedById: AdminUserId);
        AddReport(ViolationTargetType.JOB, 777, createdAt: t.AddHours(2), resolvedById: 2);       // tin không còn
        AddReport(ViolationTargetType.COMPANY, 888, createdAt: t.AddHours(3));                    // công ty không còn
        AddReport(ViolationTargetType.JOB, JobId, createdAt: t.AddHours(4), deletedAt: DateTime.Now);   // báo cáo đã xóa

        var result = await List();

        result.TotalCount.Should().Be(4);
        result.TotalPages.Should().Be(1);
        result.Page.Should().Be(1);
        result.PageSize.Should().Be(20);
        var items = result.Items.ToList();
        items.Select(i => i.TargetTitle).Should().Equal("Doanh nghiệp #888", "Tin tuyển dụng #777", "Công ty Lừa", "Việc nhẹ lương cao");
        items.Should().OnlyContain(i => i.ReporterName == "Phạm Dũng" && i.ReporterId == CandidateId && i.Reason == "Lừa đảo");

        var resolved = items.Single(i => i.TargetId == CompanyId);
        resolved.Status.Should().Be(ViolationStatus.RESOLVED);
        resolved.ResolvedById.Should().Be(AdminUserId);
        resolved.ResolvedByName.Should().Be("Kiểm Duyệt");
        items.Single(i => i.TargetId == 777).ResolvedByName.Should().Be("chi_username");   // không có họ tên => username
        items.Single(i => i.TargetId == 888).ResolvedByName.Should().BeNull();
    }

    [Fact]
    public async Task GetViolationReports_LocTheoTrangThai_ChiTraTrangThaiDo()
    {
        AddReport(ViolationTargetType.JOB, JobId);
        AddReport(ViolationTargetType.JOB, JobId, ViolationStatus.RESOLVED);

        var pending = await List(ViolationStatus.PENDING);
        var resolved = await List(ViolationStatus.RESOLVED);

        pending.Items.Should().ContainSingle().Which.Status.Should().Be(ViolationStatus.PENDING);
        resolved.Items.Should().ContainSingle().Which.Status.Should().Be(ViolationStatus.RESOLVED);
    }

    [Theory]
    [InlineData(2, 2, 2, 2, 2, 3)]     // trang 2 cỡ 2 trên 5 bản ghi: còn 2, tổng 3 trang
    [InlineData(3, 2, 3, 2, 1, 3)]
    [InlineData(0, 0, 1, 20, 5, 1)]    // tham số không hợp lệ => mặc định
    [InlineData(-3, -1, 1, 20, 5, 1)]
    public async Task GetViolationReports_PhanTrang_ChuanHoaThamSoVaTinhTongTrang(
        int page, int pageSize, int expectedPage, int expectedPageSize, int expectedItems, int expectedTotalPages)
    {
        var t = new DateTime(2026, 12, 1);
        for (var i = 0; i < 5; i++) AddReport(ViolationTargetType.JOB, JobId, createdAt: t.AddHours(i));

        var result = await List(page: page, pageSize: pageSize);

        result.Page.Should().Be(expectedPage);
        result.PageSize.Should().Be(expectedPageSize);
        result.TotalCount.Should().Be(5);
        result.TotalPages.Should().Be(expectedTotalPages);
        result.Items.Should().HaveCount(expectedItems);
    }

    // VIO-UT-029 — [BUG-VIO-04]
    [Fact]
    public async Task GetViolationReports_PageSizeQuaLon_GioiHan100()
    {
        var t = new DateTime(2026, 12, 1);
        for (var i = 0; i < 3; i++) AddReport(ViolationTargetType.JOB, JobId, createdAt: t.AddHours(i));

        var result = await List(page: 1, pageSize: 10000);

        result.PageSize.Should().Be(100);
        result.Items.Should().HaveCount(3);
        result.TotalPages.Should().Be(1);
    }

    [Fact]
    public async Task GetViolationReports_KhongCoBaoCao_TraRongVaKhongCoTrang()
    {
        var result = await List();

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
        result.TotalPages.Should().Be(0);
    }

    // ===================== Tên hiển thị (BR-04, BR-06, BUG-VIO-03) =====================

    private void SetNames(string candidateFullName, string? userFullName, string username)
    {
        var candidate = _context.Candidates.Single(c => c.Id == CandidateId);
        candidate.FullName = candidateFullName;
        var user = _context.Users.Single(u => u.Id == CandidateId);
        user.FullName = userFullName;
        user.Username = username;
        _context.SaveChanges();
    }

    [Fact]
    public async Task CreateViolationReport_NguoiDungKhongCoHoTen_TenLaUsername()
    {
        SetNames("", null, "hr01");
        _currentUser.UserId.Returns(CandidateId);

        var dto = await Create(ViolationTargetType.JOB, JobId, "Lừa đảo");

        dto.ReporterName.Should().Be("hr01");
    }

    [Fact]
    public async Task CreateViolationReport_UngVienHoTenRong_LuiVeTenNguoiDung()
    {
        SetNames("", "Phạm Dũng", "uv");
        _currentUser.UserId.Returns(CandidateId);

        var dto = await Create(ViolationTargetType.JOB, JobId, "Lừa đảo");

        dto.ReporterName.Should().Be("Phạm Dũng");
    }

    [Fact]
    public async Task GetViolationReports_HoTenRong_LuiVeGiaTriKeTiep()
    {
        SetNames("", "Phạm Dũng", "uv");
        var admin = _context.Users.Single(u => u.Id == AdminUserId);
        admin.FullName = "";
        _context.SaveChanges();
        AddReport(ViolationTargetType.JOB, JobId, ViolationStatus.RESOLVED, resolvedById: AdminUserId);

        var item = (await List()).Items.Should().ContainSingle().Subject;

        item.ReporterName.Should().Be("Phạm Dũng");
        item.ResolvedByName.Should().Be("kiemduyet");
    }
}
