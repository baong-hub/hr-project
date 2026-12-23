using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Reports.Dtos;
using HR.Application.Reports.Queries.GetAdminSummary;
using HR.Application.Reports.Queries.GetEmployerSummary;
using HR.Application.Reports.Queries.GetRecruitmentFunnel;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Reports;

/// <summary>
/// Kiểm thử báo cáo: phễu tuyển dụng của NTD, tổng quan hệ thống của Admin và các nhánh còn lại của tổng quan NTD.
/// </summary>
public class ReportsCoverageTests : IDisposable
{
    private const int EmployerUserId = 1, EmployerId = 10, OtherEmployerId = 20, CompanyId = 100;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private int _nextId = 1;

    public ReportsCoverageTests()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new ApplicationDbContext(options);
        _currentUser = Substitute.For<ICurrentUserService>();
        _currentUser.UserId.Returns(EmployerUserId);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void SeedEmployers()
    {
        _context.Employers.AddRange(
            new Employer { Id = EmployerId, UserId = EmployerUserId, CompanyId = CompanyId },
            new Employer { Id = OtherEmployerId, UserId = 2, CompanyId = 200 });
        _context.SaveChanges();
    }

    private Job AddJob(int employerId = EmployerId, JobStatus status = JobStatus.PUBLISHED, DateTime? createdAt = null,
        DateTime? expiredAt = null, DateTime? deletedAt = null, string? title = null)
    {
        var id = _nextId++;
        var job = new Job
        {
            Id = id, EmployerId = employerId, CompanyId = employerId == EmployerId ? CompanyId : 200,
            Title = title ?? $"Tin {id}", Status = status, CreatedAt = createdAt ?? DateTime.Now,
            ExpiredAt = expiredAt ?? DateTime.Today.AddDays(30), DeletedAt = deletedAt
        };
        _context.Jobs.Add(job);
        _context.SaveChanges();
        return job;
    }

    private ApplicationEntity AddApp(int jobId, ApplicationStatus status, DateTime appliedAt, DateTime? updatedAt = null, DateTime? deletedAt = null)
    {
        var app = new ApplicationEntity
        {
            Id = _nextId++, JobId = jobId, CandidateId = 500, CandidateCvId = 600, Status = status,
            AppliedAt = appliedAt, UpdatedAt = updatedAt ?? appliedAt, DeletedAt = deletedAt
        };
        _context.Applications.Add(app);
        _context.SaveChanges();
        return app;
    }

    private void AddInterview(int applicationId, InterviewStatus status = InterviewStatus.INTERVIEW_SCHEDULED, DateTime? deletedAt = null)
    {
        _context.Interviews.Add(new Interview
        {
            Id = _nextId++, ApplicationId = applicationId, RoundName = "Vòng 1", InterviewerId = EmployerId,
            StartTime = DateTime.Today, EndTime = DateTime.Today.AddHours(1), Status = status, DeletedAt = deletedAt
        });
        _context.SaveChanges();
    }

    private void AddOffer(int applicationId, int jobId, JobOfferStatus status, DateTime? issuedAt = null,
        DateTime? respondedAt = null, DateTime? signedAt = null, DateTime? deletedAt = null)
    {
        _context.JobOffers.Add(new JobOffer
        {
            Id = _nextId++, ApplicationId = applicationId, JobId = jobId, CandidateId = 500, CreatedByEmployerId = EmployerId,
            PositionTitle = "Vị trí", Status = status, IssuedAt = issuedAt ?? DateTime.Today, RespondedAt = respondedAt,
            SignedAt = signedAt, DeletedAt = deletedAt
        });
        _context.SaveChanges();
    }

    // ===================== GetRecruitmentFunnelQueryHandler =====================

    private Task<RecruitmentFunnelDto> Funnel(string? from = null, string? to = null) =>
        new GetRecruitmentFunnelQueryHandler(_context, _currentUser).Handle(new GetRecruitmentFunnelQuery(from, to), CancellationToken.None);

    private static void ShouldBeAllZero(RecruitmentFunnelDto dto)
    {
        dto.Stages.Select(s => s.Stage).Should().Equal("APPLIED", "SCREENING", "SHORTLISTED", "INTERVIEW", "OFFER", "HIRED", "REJECTED");
        dto.Stages.Should().OnlyContain(s => s.Count == 0);
    }

    [Fact]
    public async Task GetRecruitmentFunnel_KhongPhaiNhaTuyenDung_NemForbidden()
    {
        var act = () => Funnel();

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task GetRecruitmentFunnel_ChuaCoTin_TraPheuToanSoKhong()
    {
        SeedEmployers();
        var otherJob = AddJob(OtherEmployerId);
        AddApp(otherJob.Id, ApplicationStatus.HIRED, DateTime.Today);
        AddJob(deletedAt: DateTime.Now);   // tin đã xóa không tính

        ShouldBeAllZero(await Funnel());
    }

    [Fact]
    public async Task GetRecruitmentFunnel_KhongCoDonTrongKhoang_TraPheuToanSoKhong()
    {
        SeedEmployers();
        var job = AddJob();
        AddApp(job.Id, ApplicationStatus.APPLIED, new DateTime(2026, 1, 5));

        ShouldBeAllZero(await Funnel("2026-02-01", "2026-02-28"));
    }

    [Fact]
    public async Task GetRecruitmentFunnel_CoDuLieu_TinhLuyKeTheoGiaiDoanVaBangChung()
    {
        SeedEmployers();
        var job = AddJob();
        var otherJob = AddJob(OtherEmployerId);
        var d = new DateTime(2026, 12, 1);

        AddApp(job.Id, ApplicationStatus.APPLIED, d);                                   // a1
        AddApp(job.Id, ApplicationStatus.SCREENING, d);                                 // a2
        AddApp(job.Id, ApplicationStatus.SHORTLISTED, d);                               // a3
        AddApp(job.Id, ApplicationStatus.INTERVIEW, d);                                 // a4
        var a5 = AddApp(job.Id, ApplicationStatus.APPLIED, d);                          // có lịch phỏng vấn => tính vào INTERVIEW
        AddInterview(a5.Id);
        var a6 = AddApp(job.Id, ApplicationStatus.SCREENING, d);                        // có offer => tính vào OFFER
        AddOffer(a6.Id, job.Id, JobOfferStatus.PENDING);
        AddApp(job.Id, ApplicationStatus.HIRED, d);                                     // a7
        var a8 = AddApp(job.Id, ApplicationStatus.REJECTED, d);                         // bị loại sau phỏng vấn
        AddInterview(a8.Id, InterviewStatus.INTERVIEW_COMPLETED);
        var a9 = AddApp(job.Id, ApplicationStatus.OFFER, d);                            // offer đã chấp nhận => HIRED
        AddOffer(a9.Id, job.Id, JobOfferStatus.ACCEPTED);
        var a10 = AddApp(job.Id, ApplicationStatus.APPLIED, d);                         // lịch PV / offer đã xóa không tính
        AddInterview(a10.Id, deletedAt: DateTime.Now);
        AddOffer(a10.Id, job.Id, JobOfferStatus.ACCEPTED, deletedAt: DateTime.Now);
        AddApp(job.Id, ApplicationStatus.HIRED, d, deletedAt: DateTime.Now);            // đơn đã xóa
        AddApp(otherJob.Id, ApplicationStatus.HIRED, d);                                // tin của NTD khác

        var result = await Funnel();

        result.Stages.Select(s => (s.Stage, s.Count)).Should().Equal(
            ("APPLIED", 10),
            ("SCREENING", 8),
            ("SHORTLISTED", 7),
            ("INTERVIEW", 6),
            ("OFFER", 3),
            ("HIRED", 2),
            ("REJECTED", 1));
    }

    [Fact]
    public async Task GetRecruitmentFunnel_LocTheoNgay_DenNgayTinhTronNgay()
    {
        SeedEmployers();
        var job = AddJob();
        AddApp(job.Id, ApplicationStatus.APPLIED, new DateTime(2026, 12, 4, 23, 0, 0));   // trước khoảng
        AddApp(job.Id, ApplicationStatus.APPLIED, new DateTime(2026, 12, 5));             // đầu khoảng
        AddApp(job.Id, ApplicationStatus.HIRED, new DateTime(2026, 12, 10, 18, 0, 0));    // cuối ngày "đến"
        AddApp(job.Id, ApplicationStatus.APPLIED, new DateTime(2026, 12, 11));            // sau khoảng

        var both = await Funnel("2026-12-05", "2026-12-10");
        var fromOnly = await Funnel(from: "2026-12-05");
        var toOnly = await Funnel(to: "2026-12-04");

        both.Stages.Single(s => s.Stage == "APPLIED").Count.Should().Be(2);
        both.Stages.Single(s => s.Stage == "HIRED").Count.Should().Be(1);
        fromOnly.Stages.Single(s => s.Stage == "APPLIED").Count.Should().Be(3);
        toOnly.Stages.Single(s => s.Stage == "APPLIED").Count.Should().Be(1);
    }

    // ===================== GetAdminSummaryQueryHandler =====================

    private Task<AdminSummaryDto> Admin(string? from = null, string? to = null, string? range = null)
    {
        _currentUser.HasPermission("report:view_all").Returns(true);
        return new GetAdminSummaryQueryHandler(_context, _currentUser).Handle(new GetAdminSummaryQuery(from, to, range), CancellationToken.None);
    }

    private void AddCompany(DateTime createdAt, DateTime? deletedAt = null)
    {
        _context.Companies.Add(new Company { Id = _nextId++, Name = "Cty", CreatedAt = createdAt, DeletedAt = deletedAt });
        _context.SaveChanges();
    }

    private void AddCandidate(DateTime createdAt)
    {
        _context.Candidates.Add(new Candidate { Id = _nextId++, FullName = "UV", CreatedAt = createdAt });
        _context.SaveChanges();
    }

    [Fact]
    public async Task GetAdminSummary_KhongCoQuyenXemBaoCaoHeThong_NemForbidden()
    {
        _currentUser.HasPermission("report:view_all").Returns(false);
        var handler = new GetAdminSummaryQueryHandler(_context, _currentUser);

        var act = () => handler.Handle(new GetAdminSummaryQuery(), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task GetAdminSummary_KhoangTuyChon_DemKyHienTaiVaKyTruocCungDoDai()
    {
        // Kỳ hiện tại 11/01–20/01 (đến ngày tính trọn ngày), kỳ trước 01/01–10/01
        var cur = new DateTime(2026, 1, 15);
        var prev = new DateTime(2026, 1, 5);
        AddCompany(cur); AddCompany(cur); AddCompany(prev);
        AddCompany(cur, deletedAt: DateTime.Now);                 // đã xóa
        AddCandidate(cur); AddCandidate(prev); AddCandidate(prev); AddCandidate(prev); AddCandidate(prev);
        AddJob(createdAt: cur); AddJob(createdAt: new DateTime(2026, 1, 20, 23, 0, 0));
        AddJob(createdAt: new DateTime(2026, 1, 21));             // sau khoảng
        var prevJob = AddJob(createdAt: prev);
        AddApp(prevJob.Id, ApplicationStatus.APPLIED, cur);
        AddApp(prevJob.Id, ApplicationStatus.APPLIED, prev, deletedAt: DateTime.Now);

        var result = await Admin(from: "2026-01-11", to: "2026-01-20");

        result.TotalCompanies.Should().Be(2);
        result.CompaniesTrendPercentage.Should().Be(100);         // 2 so với 1
        result.TotalCandidates.Should().Be(1);
        result.CandidatesTrendPercentage.Should().Be(-75);        // 1 so với 4
        result.TotalJobs.Should().Be(2);
        result.JobsTrendPercentage.Should().Be(100);
        result.JobsTrendLabel.Should().Be("Tăng trưởng nhanh");
        result.TotalApplications.Should().Be(1);
        result.ApplicationsTrendPercentage.Should().Be(100);      // kỳ trước 0 => 100%
        result.ApplicationsTrendLabel.Should().Be("Tăng trưởng nhanh");
    }

    [Theory]
    [InlineData(6, 5, 20, "Tăng trưởng nhanh")]
    [InlineData(11, 10, 10, "Tăng trưởng ổn định")]
    [InlineData(5, 5, 0, "Ổn định")]
    [InlineData(0, 0, 0, "Ổn định")]
    [InlineData(4, 5, -20, "Giảm nhẹ")]
    [InlineData(3, 5, -40, "Cần thúc đẩy")]
    [InlineData(0, 3, -100, "Cần thúc đẩy")]
    public async Task GetAdminSummary_XuHuongTinDang_TinhPhanTramVaNhan(int current, int previous, int expectedPct, string expectedLabel)
    {
        for (var i = 0; i < current; i++) AddJob(createdAt: new DateTime(2026, 1, 15));
        for (var i = 0; i < previous; i++) AddJob(createdAt: new DateTime(2026, 1, 5));

        var result = await Admin(from: "2026-01-11", to: "2026-01-20");

        result.TotalJobs.Should().Be(current);
        result.JobsTrendPercentage.Should().Be(expectedPct);
        result.JobsTrendLabel.Should().Be(expectedLabel);
        result.ApplicationsTrendPercentage.Should().Be(0);
        result.ApplicationsTrendLabel.Should().Be("Ổn định");
    }

    [Fact]
    public async Task GetAdminSummary_DenNgayTruocTuNgay_TuDongDaoNguoc()
    {
        AddJob(createdAt: new DateTime(2026, 1, 15));

        var result = await Admin(from: "2026-01-20", to: "2026-01-11");

        result.TotalJobs.Should().Be(1);
    }

    [Fact]
    public async Task GetAdminSummary_DenNgayCoGio_KhongMoRongDenCuoiNgay()
    {
        AddJob(createdAt: new DateTime(2026, 1, 20, 10, 0, 0));
        AddJob(createdAt: new DateTime(2026, 1, 20, 18, 0, 0));

        var result = await Admin(from: "2026-01-11", to: "2026-01-20 12:00");

        result.TotalJobs.Should().Be(1);
    }

    [Fact]
    public async Task GetAdminSummary_ChiCoTuNgay_TinhDenHienTai()
    {
        AddJob(createdAt: DateTime.Now.AddDays(-2));
        AddJob(createdAt: DateTime.Now.AddDays(-40));

        var result = await Admin(from: DateTime.Today.AddDays(-5).ToString("yyyy-MM-dd"), to: "khong-phai-ngay");

        result.TotalJobs.Should().Be(1);
    }

    [Theory]
    [InlineData(null, null)]              // mặc định 30 ngày
    [InlineData("khong-phai-ngay", null)] // ngày sai => mặc định
    [InlineData(null, "30")]
    [InlineData(null, "abc")]             // khoảng không hỗ trợ => 30 ngày
    public async Task GetAdminSummary_Mac30Ngay_DemTrong30NgayVaSoVoi30NgayTruoc(string? from, string? range)
    {
        AddJob(createdAt: DateTime.Now.AddDays(-20));
        AddJob(createdAt: DateTime.Now.AddDays(-40));
        AddJob(createdAt: DateTime.Now.AddDays(-45));
        AddJob(createdAt: DateTime.Now.AddDays(-70));    // ngoài cả hai kỳ

        var result = await Admin(from: from, range: range);

        result.TotalJobs.Should().Be(1);
        result.JobsTrendPercentage.Should().Be(-50);
        result.JobsTrendLabel.Should().Be("Cần thúc đẩy");
        result.TotalJobsAllTime.Should().Be(4);
    }

    [Fact]
    public async Task GetAdminSummary_Khoang7Ngay_SoVoi7NgayTruocDo()
    {
        AddCompany(DateTime.Now.AddDays(-3));
        AddCompany(DateTime.Now.AddDays(-10));
        AddCompany(DateTime.Now.AddDays(-12));
        AddCompany(DateTime.Now.AddDays(-20));   // ngoài cả hai kỳ

        var result = await Admin(range: "7");

        result.TotalCompanies.Should().Be(1);
        result.CompaniesTrendPercentage.Should().Be(-50);
    }

    [Fact]
    public async Task GetAdminSummary_KhoangThang_TuDauThangSoVoiThangTruoc()
    {
        var monthStart = new DateTime(DateTime.Now.Year, DateTime.Now.Month, 1);
        AddCandidate(monthStart);
        AddCandidate(monthStart.AddMonths(-1).AddDays(1));
        AddCandidate(monthStart.AddMonths(-1).AddDays(2));
        AddCandidate(monthStart.AddMonths(-2));   // ngoài cả hai kỳ

        var result = await Admin(range: "MONTH");

        result.TotalCandidates.Should().Be(1);
        result.CandidatesTrendPercentage.Should().Be(-50);
    }

    [Fact]
    public async Task GetAdminSummary_TinDangHoatDong_LaAnhChupHienTaiKhongTheoKy()
    {
        AddJob(status: JobStatus.PUBLISHED, createdAt: new DateTime(2020, 1, 1));                         // cũ nhưng vẫn đang tuyển
        AddJob(status: JobStatus.PUBLISHED);
        AddJob(status: JobStatus.PUBLISHED, expiredAt: DateTime.Today.AddDays(-1));                        // hết hạn
        AddJob(status: JobStatus.DRAFT);
        AddJob(status: JobStatus.PUBLISHED, deletedAt: DateTime.Now);                                      // đã xóa

        var result = await Admin(range: "7");

        result.ActiveJobs.Should().Be(2);
        result.TotalJobsAllTime.Should().Be(4);
        result.ActiveJobsRate.Should().Be(50.0);
    }

    [Fact]
    public async Task GetAdminSummary_KhongCoTinNao_TyLeHoatDongBangKhong()
    {
        var result = await Admin();

        result.ActiveJobs.Should().Be(0);
        result.ActiveJobsRate.Should().Be(0);
        result.TotalJobsAllTime.Should().Be(0);
    }

    // ===================== GetEmployerSummaryQueryHandler =====================

    private Task<EmployerSummaryDto> EmployerSummary(string? from, string? to) =>
        new GetEmployerSummaryQueryHandler(_context, _currentUser).Handle(new GetEmployerSummaryQuery(from, to), CancellationToken.None);

    [Fact]
    public async Task GetEmployerSummary_KhongPhaiNhaTuyenDung_NemForbidden()
    {
        var act = () => EmployerSummary(null, null);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task GetEmployerSummary_ChuaCoTin_TraToanSoKhong()
    {
        SeedEmployers();
        AddJob(OtherEmployerId);

        var result = await EmployerSummary(null, null);

        result.Should().Be(new EmployerSummaryDto(0, 0, 0, 0.0));
    }

    [Fact]
    public async Task GetEmployerSummary_DayDu_TinhPhongVanOfferVaThoiGianTuyen()
    {
        SeedEmployers();
        var today = DateTime.Today;
        var j1 = AddJob(status: JobStatus.PUBLISHED, title: "Tin 1");
        var j2 = AddJob(status: JobStatus.CLOSED, title: "Tin 2");
        AddJob(status: JobStatus.DRAFT, title: "Tin 3");
        var other = AddJob(OtherEmployerId);

        var a1 = AddApp(j1.Id, ApplicationStatus.HIRED, today.AddDays(-8), updatedAt: today.AddDays(-2));   // không có offer: dùng lần cập nhật cuối => 6 ngày
        var a2 = AddApp(j1.Id, ApplicationStatus.HIRED, today.AddDays(-6), updatedAt: today);
        AddOffer(a2.Id, j1.Id, JobOfferStatus.ACCEPTED, issuedAt: today.AddDays(-5), respondedAt: today.AddDays(-4));   // 2 ngày
        var a3 = AddApp(j2.Id, ApplicationStatus.INTERVIEW, today.AddDays(-5));
        AddInterview(a3.Id, InterviewStatus.INTERVIEW_COMPLETED);
        AddInterview(a3.Id, InterviewStatus.INTERVIEW_SCHEDULED);
        AddInterview(a3.Id, InterviewStatus.INTERVIEW_COMPLETED, deletedAt: DateTime.Now);
        AddOffer(a3.Id, j2.Id, JobOfferStatus.PENDING, issuedAt: today.AddDays(-3));
        AddOffer(a3.Id, j2.Id, JobOfferStatus.PENDING, issuedAt: today.AddDays(-30));      // ngoài khoảng
        AddApp(j1.Id, ApplicationStatus.APPLIED, today.AddDays(-20));                     // ngoài khoảng
        AddApp(other.Id, ApplicationStatus.HIRED, today.AddDays(-3));                     // NTD khác
        _context.JobViewLogs.AddRange(
            new JobViewLog { JobId = j1.Id, IpAddress = "1", ViewedAt = today.AddDays(-7) },
            new JobViewLog { JobId = j1.Id, IpAddress = "2", ViewedAt = today.AddDays(-1) },
            new JobViewLog { JobId = j1.Id, IpAddress = "3", ViewedAt = today.AddDays(-40) },
            new JobViewLog { JobId = other.Id, IpAddress = "4", ViewedAt = today });
        _context.SaveChanges();

        var result = await EmployerSummary(today.AddDays(-10).ToString("yyyy-MM-dd"), today.ToString("yyyy-MM-dd"));

        result.TotalActiveJobs.Should().Be(1);
        result.TotalApplications.Should().Be(3);
        result.TotalViews.Should().Be(2);
        result.AverageApplyRate.Should().Be(150.0);
        result.TotalInterviews.Should().Be(2);
        result.CompletedInterviews.Should().Be(1);
        result.TotalOffers.Should().Be(2);
        result.TotalHired.Should().Be(1);
        result.OfferAcceptanceRate.Should().Be(50.0);
        result.AverageTimeToHireDays.Should().Be(4.0);
        result.TopJobs!.Select(j => (j.Title, j.Applications, j.Views, j.ApplyRate, j.Status)).Should().Equal(
            ("Tin 1", 2, 2, 100.0, "PUBLISHED"),
            ("Tin 2", 1, 0, 100.0, "CLOSED"),
            ("Tin 3", 0, 0, 0.0, "DRAFT"));
    }

    [Fact]
    public async Task GetEmployerSummary_KhongCoOfferTrongKy_DemTheoTrangThaiDon()
    {
        SeedEmployers();
        var today = DateTime.Today;
        var job = AddJob();
        var hired = AddApp(job.Id, ApplicationStatus.HIRED, today.AddDays(-3), updatedAt: today.AddDays(-1));
        AddApp(job.Id, ApplicationStatus.OFFER, today.AddDays(-3));
        AddApp(job.Id, ApplicationStatus.APPLIED, today.AddDays(-3));
        // Offer chấp nhận nhưng phát hành ngoài kỳ, không có thời điểm phản hồi/ký => dùng UpdatedAt
        AddOffer(hired.Id, job.Id, JobOfferStatus.ACCEPTED, issuedAt: today.AddDays(-100));

        var result = await EmployerSummary(null, null);

        result.TotalOffers.Should().Be(2);
        result.TotalHired.Should().Be(1);
        result.OfferAcceptanceRate.Should().Be(50.0);
        result.AverageTimeToHireDays.Should().Be(2.0);
        result.TotalViews.Should().Be(0);
        result.AverageApplyRate.Should().Be(100.0);   // có đơn nhưng không có lượt xem
        result.TotalInterviews.Should().Be(0);
    }

    [Fact]
    public async Task GetEmployerSummary_KhongCoDonTrongKy_CacChiSoBangKhong()
    {
        SeedEmployers();
        var job = AddJob();
        AddApp(job.Id, ApplicationStatus.HIRED, DateTime.Today.AddDays(-100));

        var result = await EmployerSummary(null, null);

        result.TotalActiveJobs.Should().Be(1);
        result.TotalApplications.Should().Be(0);
        result.AverageApplyRate.Should().Be(0.0);
        result.TotalInterviews.Should().Be(0);
        result.CompletedInterviews.Should().Be(0);
        result.TotalOffers.Should().Be(0);
        result.TotalHired.Should().Be(0);
        result.AverageTimeToHireDays.Should().Be(0.0);
        result.OfferAcceptanceRate.Should().Be(0.0);
    }

    [Fact]
    public async Task GetEmployerSummary_OfferDaKyMaChuaPhanHoi_DungThoiDiemKy()
    {
        SeedEmployers();
        var today = DateTime.Today;
        var job = AddJob();
        var hired = AddApp(job.Id, ApplicationStatus.HIRED, today.AddDays(-9), updatedAt: today);
        AddOffer(hired.Id, job.Id, JobOfferStatus.ACCEPTED, issuedAt: today.AddDays(-8), signedAt: today.AddDays(-6));

        var result = await EmployerSummary(null, null);

        result.AverageTimeToHireDays.Should().Be(3.0);
    }

    // RPT-UT-009
    [Fact]
    public async Task GetEmployerSummary_KhongTruyenNgay_Mac30NgayTinhDenHetHomNay()
    {
        SeedEmployers();
        var today = DateTime.Today;
        var job = AddJob();
        AddApp(job.Id, ApplicationStatus.APPLIED, today.AddDays(-30));
        AddApp(job.Id, ApplicationStatus.APPLIED, today.AddDays(-31));
        AddApp(job.Id, ApplicationStatus.APPLIED, today.AddHours(23));

        var result = await EmployerSummary(null, null);

        result.TotalApplications.Should().Be(2);
    }

    // RPT-UT-010
    [Fact]
    public async Task GetEmployerSummary_TinDaXoaMem_KhongTinhVaoTopJobsVaSoTinHoatDong()
    {
        SeedEmployers();
        var today = DateTime.Today;
        var live = AddJob(title: "Tin còn");
        var deleted = AddJob(title: "Tin đã xoá", deletedAt: DateTime.Now);
        AddApp(live.Id, ApplicationStatus.APPLIED, today.AddDays(-1));
        AddApp(deleted.Id, ApplicationStatus.APPLIED, today.AddDays(-1));
        AddApp(deleted.Id, ApplicationStatus.APPLIED, today.AddDays(-2));

        var result = await EmployerSummary(null, null);

        result.TotalActiveJobs.Should().Be(1);
        result.TotalApplications.Should().Be(1);
        result.TopJobs!.Select(j => j.JobId).Should().Equal(live.Id);
    }

    // RPT-UT-011
    [Fact]
    public async Task GetEmployerSummary_HonNamTin_TopJobsChiLay5()
    {
        SeedEmployers();
        var today = DateTime.Today;
        var appsPerJob = new[] { 5, 4, 3, 3, 2, 1, 0 };
        var viewsPerJob = new[] { 0, 0, 1, 2, 0, 0, 0 };
        var jobs = appsPerJob.Select((_, i) => AddJob(title: $"T{i}")).ToList();
        for (var i = 0; i < jobs.Count; i++)
        {
            for (var a = 0; a < appsPerJob[i]; a++) AddApp(jobs[i].Id, ApplicationStatus.APPLIED, today.AddDays(-1));
            for (var v = 0; v < viewsPerJob[i]; v++)
                _context.JobViewLogs.Add(new JobViewLog { JobId = jobs[i].Id, IpAddress = $"{i}.{v}", ViewedAt = today.AddDays(-1) });
        }
        _context.SaveChanges();

        var result = await EmployerSummary(null, null);

        result.TopJobs.Should().HaveCount(5);
        result.TopJobs!.Select(j => j.Title).Should().Equal("T0", "T1", "T3", "T2", "T4");
    }
}
