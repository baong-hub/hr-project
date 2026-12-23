using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Jobs;
using HR.Application.Jobs.Commands.ChangeJobStatus;
using HR.Application.Jobs.Commands.CreateJob;
using HR.Application.Jobs.Commands.ModerateJob;
using HR.Application.Jobs.Commands.PromoteJob;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using ApplicationEntity = HR.Domain.Entities.Application;

namespace HR.UnitTests.Jobs;

/// <summary>
/// Kiểm thử các lệnh quản lý tin tuyển dụng: đổi trạng thái, kiểm duyệt, đẩy tin, sửa, xoá và các nhánh còn thiếu của tạo tin.
/// </summary>
public class JobCommandsCoverageTests : IDisposable
{
    private const int CompanyId = 1;
    private const int OtherCompanyId = 2;
    private const int OwnerUserId = 100;       // NTD đăng tin (Employer 10, công ty 1)
    private const int ColleagueUserId = 300;   // NTD khác cùng công ty 1 (Employer 30)
    private const int OtherUserId = 200;       // NTD công ty khác (Employer 20, công ty 2)
    private const int AdminUserId = 999;

    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly INotificationSender _notificationSender = Substitute.For<INotificationSender>();

    public JobCommandsCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        _context.Companies.Add(new Company { Id = CompanyId, Code = "C1", Name = "Tech Corp", IsVerified = true });
        _context.Companies.Add(new Company { Id = OtherCompanyId, Code = "C2", Name = "Other Corp", IsVerified = true });
        _context.Users.Add(new User { Id = OwnerUserId, Email = "owner@tech.vn", FullName = "Owner" });
        _context.Users.Add(new User { Id = ColleagueUserId, Email = "hr@tech.vn", FullName = "Colleague" });
        _context.Users.Add(new User { Id = OtherUserId, Email = "hr@other.vn", FullName = "Other" });
        _context.Employers.Add(new Employer { Id = 10, UserId = OwnerUserId, CompanyId = CompanyId });
        _context.Employers.Add(new Employer { Id = 30, UserId = ColleagueUserId, CompanyId = CompanyId });
        _context.Employers.Add(new Employer { Id = 20, UserId = OtherUserId, CompanyId = OtherCompanyId });
        _context.SaveChanges();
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

    private Job AddJob(int id, JobStatus status, int companyId = CompanyId, int employerId = 10, DateTime? expiredAt = null)
    {
        var job = new Job
        {
            Id = id,
            CompanyId = companyId,
            EmployerId = employerId,
            Title = $"Job {id}",
            Description = "Mô tả gốc",
            Requirements = "Yêu cầu gốc",
            City = "Hà Nội",
            Status = status,
            ExpiredAt = expiredAt ?? DateTime.Today.AddDays(30)
        };
        _context.Jobs.Add(job);
        _context.SaveChanges();
        return job;
    }

    private void AddPaidPlan(int companyId, SubscriptionPlan plan = SubscriptionPlan.PRO, DateTime? endDate = null)
    {
        _context.CompanySubscriptions.Add(new CompanySubscription
        {
            CompanyId = companyId,
            PlanName = plan,
            StartDate = DateTime.Today.AddDays(-10),
            EndDate = endDate ?? DateTime.Today.AddDays(20)
        });
        _context.SaveChanges();
    }

    private Job Reload(int id) => _context.Jobs.AsNoTracking().IgnoreQueryFilters().Single(j => j.Id == id);

    // ==================== ChangeJobStatus ====================

    private ChangeJobStatusHandler ChangeStatusHandler() => new(_context, _currentUser);

    [Fact]
    public async Task ChangeStatus_TinKhongTonTai_NemNotFound()
    {
        LoginAs(OwnerUserId);

        var act = () => ChangeStatusHandler().Handle(new ChangeJobStatusCommand(404, "CLOSED"), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
    }

    [Fact]
    public async Task ChangeStatus_NguoiDungKhongPhaiNhaTuyenDung_NemForbidden()
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(5555); // không có hồ sơ Employer, không phải Admin

        var act = () => ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PAUSED"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("JOB_FORBIDDEN_MODIFICATION");
        Reload(1).Status.Should().Be(JobStatus.PUBLISHED);
    }

    [Fact]
    public async Task ChangeStatus_TinCuaCongTyKhac_NemForbidden()
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(OtherUserId);

        var act = () => ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PAUSED"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("JOB_FORBIDDEN_MODIFICATION");
    }

    [Theory]
    [InlineData(JobStatus.PUBLISHED, "PAUSED", JobStatus.PAUSED)]
    [InlineData(JobStatus.PAUSED, "PUBLISHED", JobStatus.PUBLISHED)]
    [InlineData(JobStatus.DRAFT, "PENDING_REVIEW", JobStatus.PENDING_REVIEW)]
    [InlineData(JobStatus.REJECTED, "PENDING_REVIEW", JobStatus.PENDING_REVIEW)]
    [InlineData(JobStatus.EXPIRED, "pending_review", JobStatus.PENDING_REVIEW)]
    [InlineData(JobStatus.PENDING_REVIEW, "CLOSED", JobStatus.CLOSED)]
    [InlineData(JobStatus.PUBLISHED, "closed", JobStatus.CLOSED)]
    [InlineData(JobStatus.DRAFT, "CLOSED", JobStatus.CLOSED)]
    public async Task ChangeStatus_ChuTinChuyenTrangThaiHopLe_CapNhatTrangThai(JobStatus from, string to, JobStatus expected)
    {
        AddJob(1, from);
        LoginAs(OwnerUserId);

        var result = await ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, to), CancellationToken.None);

        result.Should().BeTrue();
        var job = Reload(1);
        job.Status.Should().Be(expected);
        job.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(JobStatus.PENDING_REVIEW, "PUBLISHED")] // tự duyệt tin của mình
    [InlineData(JobStatus.DRAFT, "PUBLISHED")]
    [InlineData(JobStatus.REJECTED, "PUBLISHED")]     // bỏ qua kiểm duyệt sau khi bị từ chối
    [InlineData(JobStatus.PUBLISHED, "REJECTED")]
    [InlineData(JobStatus.CLOSED, "CLOSED")]
    [InlineData(JobStatus.CLOSED, "PENDING_REVIEW")]
    [InlineData(JobStatus.PAUSED, "DRAFT")]
    public async Task ChangeStatus_ChuTinChuyenTrangThaiKhongChoPhep_NemForbidden(JobStatus from, string to)
    {
        AddJob(1, from);
        LoginAs(OwnerUserId);

        var act = () => ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, to), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("JOB_INVALID_STATUS_TRANSITION");
        Reload(1).Status.Should().Be(from);
    }

    [Fact]
    public async Task ChangeStatus_TinTamDungDaSuaNoiDungChuaDuyet_KhongDuocBatLai()
    {
        var job = AddJob(1, JobStatus.PAUSED);
        job.ModerationStatus = "PENDING_REVIEW";
        _context.SaveChanges();
        LoginAs(OwnerUserId);

        var act = () => ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PUBLISHED"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("JOB_INVALID_STATUS_TRANSITION");
        Reload(1).Status.Should().Be(JobStatus.PAUSED);
    }

    [Fact]
    public async Task ChangeStatus_AdminXuatBanTinChoDuyet_GhiNhanDaDuyetVaChuTinBatLaiDuocSauTamDung()
    {
        // Tin vừa sửa nội dung (chờ duyệt) được Admin xuất bản qua PATCH /status: phải tính là đã duyệt,
        // nếu không chủ tin tạm dừng rồi sẽ không bao giờ bật lại được (hồi quy của bản sửa BUG-JOB-01)
        var job = AddJob(1, JobStatus.PENDING_REVIEW);
        job.ModerationStatus = "PENDING_REVIEW";
        _context.SaveChanges();

        LoginAs(AdminUserId, isAdmin: true);
        await ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PUBLISHED"), CancellationToken.None);
        Reload(1).ModerationStatus.Should().Be("APPROVED");

        LoginAs(OwnerUserId);
        await ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PAUSED"), CancellationToken.None);
        await ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PUBLISHED"), CancellationToken.None);

        Reload(1).Status.Should().Be(JobStatus.PUBLISHED);
    }

    // JOB-UT-066 [BUG-JOB-02]
    [Fact]
    public async Task ChangeStatus_AdminTuChoiCoLyDo_LuuGhiChuKiemDuyet()
    {
        AddJob(1, JobStatus.PENDING_REVIEW);
        LoginAs(AdminUserId, isAdmin: true);

        await ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "REJECTED", "  Sai ngành  "), CancellationToken.None);

        var saved = Reload(1);
        saved.Status.Should().Be(JobStatus.REJECTED);
        saved.ModerationNotes.Should().Be("Sai ngành");
        saved.ModeratedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task ChangeStatus_NhaTuyenDungCungCongTyNhungKhongPhaiNguoiDang_NemForbidden()
    {
        // Quyền sửa trạng thái gắn với người đăng (EmployerId), không phải cả công ty
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(ColleagueUserId);

        var act = () => ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PAUSED"), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task ChangeStatus_AdminDuyetTinChoDuyet_XuatBanKhongCanHoSoNhaTuyenDung()
    {
        AddJob(1, JobStatus.PENDING_REVIEW);
        LoginAs(AdminUserId, isAdmin: true);

        var result = await ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PUBLISHED"), CancellationToken.None);

        result.Should().BeTrue();
        Reload(1).Status.Should().Be(JobStatus.PUBLISHED);
    }

    [Fact]
    public async Task ChangeStatus_XuatBanTinDaQuaHan_NemBadRequest()
    {
        AddJob(1, JobStatus.PENDING_REVIEW, expiredAt: DateTime.Today.AddDays(-1));
        LoginAs(AdminUserId, isAdmin: true);

        var act = () => ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PUBLISHED"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("JOB_ALREADY_EXPIRED");
        Reload(1).Status.Should().Be(JobStatus.PENDING_REVIEW);
    }

    [Fact]
    public async Task ChangeStatus_BatLaiTinTamDungDaQuaHan_NemBadRequest()
    {
        AddJob(1, JobStatus.PAUSED, expiredAt: DateTime.Today.AddDays(-3));
        LoginAs(OwnerUserId);

        var act = () => ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PUBLISHED"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("JOB_ALREADY_EXPIRED");
    }

    [Fact]
    public async Task ChangeStatus_XuatBanTinHetHanDungHomNay_VanChoPhep()
    {
        // Biên: hạn nộp là hôm nay vẫn còn hiệu lực
        AddJob(1, JobStatus.PAUSED, expiredAt: DateTime.Today);
        LoginAs(OwnerUserId);

        await ChangeStatusHandler().Handle(new ChangeJobStatusCommand(1, "PUBLISHED"), CancellationToken.None);

        Reload(1).Status.Should().Be(JobStatus.PUBLISHED);
    }

    [Fact]
    public async Task ChangeStatus_MoLaiTinNhapKhiGoiFreeDaDayHanMuc_NemPlanLimit()
    {
        // Gói FREE: tối đa 3 tin đang mở
        AddJob(1, JobStatus.PUBLISHED);
        AddJob(2, JobStatus.PENDING_REVIEW);
        AddJob(3, JobStatus.PAUSED);
        AddJob(4, JobStatus.DRAFT);
        LoginAs(OwnerUserId);

        var act = () => ChangeStatusHandler().Handle(new ChangeJobStatusCommand(4, "PENDING_REVIEW"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("PLAN_JOB_LIMIT_REACHED");
        Reload(4).Status.Should().Be(JobStatus.DRAFT);
    }

    [Fact]
    public async Task ChangeStatus_MoLaiTinNhapKhiConHanMuc_ChoPhep()
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddJob(2, JobStatus.CLOSED); // tin đóng không chiếm hạn mức
        AddJob(3, JobStatus.DRAFT);
        LoginAs(OwnerUserId);

        await ChangeStatusHandler().Handle(new ChangeJobStatusCommand(3, "PENDING_REVIEW"), CancellationToken.None);

        Reload(3).Status.Should().Be(JobStatus.PENDING_REVIEW);
    }

    [Fact]
    public async Task ChangeStatus_BatLaiTinTamDungKhiDayHanMuc_KhongTinhThemHanMuc()
    {
        // PAUSED -> PUBLISHED: tin vốn đã chiếm hạn mức nên không bị chặn
        AddJob(1, JobStatus.PUBLISHED);
        AddJob(2, JobStatus.PENDING_REVIEW);
        AddJob(3, JobStatus.PAUSED);
        LoginAs(OwnerUserId);

        await ChangeStatusHandler().Handle(new ChangeJobStatusCommand(3, "PUBLISHED"), CancellationToken.None);

        Reload(3).Status.Should().Be(JobStatus.PUBLISHED);
    }

    [Fact]
    public async Task ChangeStatus_AdminMoLaiTinKhiDayHanMuc_KhongBiChanHanMuc()
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddJob(2, JobStatus.PUBLISHED);
        AddJob(3, JobStatus.PUBLISHED);
        AddJob(4, JobStatus.REJECTED);
        LoginAs(AdminUserId, isAdmin: true);

        await ChangeStatusHandler().Handle(new ChangeJobStatusCommand(4, "PUBLISHED"), CancellationToken.None);

        Reload(4).Status.Should().Be(JobStatus.PUBLISHED);
    }

    // ==================== ChangeJobStatusValidator ====================

    [Theory]
    [InlineData("PUBLISHED")]
    [InlineData("paused")]
    [InlineData("Closed")]
    public void ChangeStatusValidator_TrangThaiHopLe_KhongLoi(string status)
    {
        new ChangeJobStatusValidator().Validate(new ChangeJobStatusCommand(1, status)).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("", "Trạng thái không được để trống.")]
    [InlineData("ABC", "Trạng thái công việc không hợp lệ.")]
    [InlineData("99", "Trạng thái công việc không hợp lệ.")] // Enum.TryParse nhận số nhưng không phải giá trị định nghĩa
    public void ChangeStatusValidator_TrangThaiKhongHopLe_CoLoi(string status, string message)
    {
        var result = new ChangeJobStatusValidator().Validate(new ChangeJobStatusCommand(1, status));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Status" && e.ErrorMessage == message);
    }

    [Theory]
    [InlineData("REJECTED", null)]
    [InlineData("rejected", "")]
    public void ChangeStatusValidator_TuChoiKhongCoLyDo_CoLoi(string status, string? note)
    {
        var result = new ChangeJobStatusValidator().Validate(new ChangeJobStatusCommand(1, status, note));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "Note");
    }

    [Fact]
    public void ChangeStatusValidator_TuChoiCoLyDo_HopLe()
    {
        new ChangeJobStatusValidator().Validate(new ChangeJobStatusCommand(1, "REJECTED", "Nội dung sai sự thật"))
            .IsValid.Should().BeTrue();
    }

    // ==================== ModerateJob ====================

    private ModerateJobCommandHandler ModerateHandler() => new(_context, _currentUser, _notificationSender);

    [Fact]
    public async Task Moderate_TinKhongTonTai_NemNotFound()
    {
        LoginAs(AdminUserId, isAdmin: true);

        var act = () => ModerateHandler().Handle(new ModerateJobCommand(404, new ModerateJobRequest()), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
    }

    [Theory]
    [InlineData("APPROVE")]
    [InlineData("  approve ")]
    [InlineData(null)] // không gửi action -> mặc định APPROVE
    public async Task Moderate_PheDuyet_XuatBanVaXoaDiemRuiRo(string? action)
    {
        var job = AddJob(1, JobStatus.PENDING_REVIEW);
        job.RiskScore = 55;
        job.ModerationStatus = "PENDING_REVIEW";
        _context.SaveChanges();
        LoginAs(AdminUserId, isAdmin: true);

        var result = await ModerateHandler().Handle(
            new ModerateJobCommand(1, new ModerateJobRequest { Action = action!, Note = "  Hợp lệ  " }), CancellationToken.None);

        result.Should().BeTrue();
        var saved = Reload(1);
        saved.Status.Should().Be(JobStatus.PUBLISHED);
        saved.ModerationStatus.Should().Be("APPROVED");
        saved.RiskScore.Should().Be(0);
        saved.ModerationNotes.Should().Be("Hợp lệ");
        saved.ModeratedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));

        var log = _context.LogActivities.Single();
        log.ModuleName.Should().Be("JobModeration");
        log.EntityId.Should().Be(1);
        log.Action.Should().Be("MODERATE_APPROVE");
        log.UserId.Should().Be(AdminUserId);
        await _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default);
    }

    [Theory]
    [InlineData(20, 80)]  // điểm rủi ro thấp được nâng lên tối thiểu 80
    [InlineData(80, 80)]
    [InlineData(95, 95)]  // điểm cao hơn giữ nguyên
    public async Task Moderate_KhoaTin_DoiTrangThaiVaThongBaoNhaTuyenDung(int riskBefore, int riskAfter)
    {
        var job = AddJob(1, JobStatus.PUBLISHED);
        job.RiskScore = riskBefore;
        _context.SaveChanges();
        LoginAs(AdminUserId, isAdmin: true);

        await ModerateHandler().Handle(
            new ModerateJobCommand(1, new ModerateJobRequest { Action = "REJECT_LOCK", Note = "Lừa đảo" }), CancellationToken.None);

        var saved = Reload(1);
        saved.Status.Should().Be(JobStatus.REJECTED);
        saved.ModerationStatus.Should().Be("REJECTED_FRAUD");
        saved.RiskScore.Should().Be(riskAfter);
        await _notificationSender.Received(1).SendNotificationAsync(
            OwnerUserId,
            Arg.Any<string>(),
            Arg.Is<string>(c => c.Contains("Job 1") && c.Contains("Lừa đảo")),
            NotificationType.JOB_ALERT,
            "/employer/jobs",
            Arg.Any<CancellationToken>());
        _context.LogActivities.Single().Action.Should().Be("MODERATE_REJECT_LOCK");
    }

    [Fact]
    public async Task Moderate_KhoaTinKhongCoGhiChu_ThongBaoDungLyDoMacDinh()
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(AdminUserId, isAdmin: true);

        await ModerateHandler().Handle(new ModerateJobCommand(1, new ModerateJobRequest { Action = "REJECT_LOCK" }), CancellationToken.None);

        Reload(1).ModerationNotes.Should().BeNull();
        await _notificationSender.Received(1).SendNotificationAsync(
            OwnerUserId, Arg.Any<string>(), Arg.Is<string>(c => c.Contains("Không phù hợp quy chuẩn HR Portal")),
            NotificationType.JOB_ALERT, Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Moderate_KhoaTinNhaTuyenDungKhongCoTaiKhoan_KhongGuiThongBao()
    {
        _context.Employers.Add(new Employer { Id = 40, UserId = 0, CompanyId = CompanyId });
        _context.SaveChanges();
        AddJob(1, JobStatus.PUBLISHED, employerId: 40);
        LoginAs(AdminUserId, isAdmin: true);

        await ModerateHandler().Handle(new ModerateJobCommand(1, new ModerateJobRequest { Action = "REJECT_LOCK" }), CancellationToken.None);

        Reload(1).Status.Should().Be(JobStatus.REJECTED);
        await _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default);
    }

    [Fact]
    public async Task Moderate_GanCoRuiRo_ChiDoiTrangThaiKiemDuyet()
    {
        var job = AddJob(1, JobStatus.PUBLISHED);
        job.RiskScore = 35;
        _context.SaveChanges();
        LoginAs(0); // tác vụ hệ thống, không có người dùng

        await ModerateHandler().Handle(new ModerateJobCommand(1, new ModerateJobRequest { Action = "flag_risk" }), CancellationToken.None);

        var saved = Reload(1);
        saved.ModerationStatus.Should().Be("FLAGGED_RISK");
        saved.Status.Should().Be(JobStatus.PUBLISHED);
        saved.RiskScore.Should().Be(35);
        var log = _context.LogActivities.Single();
        log.Action.Should().Be("MODERATE_FLAG_RISK");
        log.UserId.Should().BeNull();
    }

    [Fact]
    public async Task Moderate_HanhDongKhongHopLe_NemBadRequestVaKhongLuu()
    {
        AddJob(1, JobStatus.PENDING_REVIEW);
        LoginAs(AdminUserId, isAdmin: true);

        var act = () => ModerateHandler().Handle(new ModerateJobCommand(1, new ModerateJobRequest { Action = "DELETE" }), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_ACTION");
        Reload(1).Status.Should().Be(JobStatus.PENDING_REVIEW);
        _context.LogActivities.Should().BeEmpty();
    }

    // ==================== PromoteJob ====================

    private PromoteJobCommandHandler PromoteHandler() => new(_context, _currentUser);

    [Fact]
    public async Task Promote_TinKhongTonTai_NemNotFound()
    {
        LoginAs(OwnerUserId);

        var act = () => PromoteHandler().Handle(new PromoteJobCommand(404, new PromoteJobDto("URGENT_7_DAYS")), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
    }

    [Fact]
    public async Task Promote_TinDaXoaMem_NemNotFound()
    {
        var job = AddJob(1, JobStatus.PUBLISHED);
        job.DeletedAt = DateTime.Now;
        _context.SaveChanges();
        LoginAs(AdminUserId, isAdmin: true);

        var act = () => PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("URGENT_7_DAYS")), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData(OtherUserId)] // NTD công ty khác
    [InlineData(5555)]        // không phải NTD
    public async Task Promote_KhongPhaiChuTinVaKhongPhaiAdmin_NemForbidden(int userId)
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddPaidPlan(OtherCompanyId);
        LoginAs(userId);

        var act = () => PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("URGENT_7_DAYS")), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("FORBIDDEN");
    }

    [Fact]
    public async Task Promote_CongTyChuaCoGoi_NemSubscriptionRequired()
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(OwnerUserId);

        var act = () => PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("URGENT_7_DAYS")), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("SUBSCRIPTION_REQUIRED");
        Reload(1).IsUrgent.Should().BeFalse();
    }

    [Theory]
    [InlineData(SubscriptionPlan.FREE, 20)]  // gói FREE còn hạn không được dùng
    [InlineData(SubscriptionPlan.PRO, -1)]   // gói trả phí đã hết hạn
    public async Task Promote_GoiKhongHopLe_NemSubscriptionRequired(SubscriptionPlan plan, int endInDays)
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddPaidPlan(CompanyId, plan, DateTime.Today.AddDays(endInDays));
        LoginAs(OwnerUserId);

        var act = () => PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("URGENT_7_DAYS")), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("SUBSCRIPTION_REQUIRED");
    }

    // JOB-UT-095 [BUG-JOB-04]
    [Theory]
    [InlineData("FOO")]
    [InlineData("VIP_999")]
    public async Task Promote_GoiKhongXacDinh_NemBadRequestVaKhongThayDoi(string package)
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddPaidPlan(CompanyId, SubscriptionPlan.BUSINESS, DateTime.Today.AddDays(30));
        LoginAs(OwnerUserId);

        var act = () => PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto(package)), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_PACKAGE_TYPE");
        var saved = Reload(1);
        saved.IsFeatured.Should().BeFalse();
        saved.IsUrgent.Should().BeFalse();
        saved.FeaturedUntil.Should().BeNull();
        saved.UrgentUntil.Should().BeNull();
        saved.PriorityOrder.Should().Be(0);
        _context.LogActivities.Should().BeEmpty();
    }

    [Fact]
    public async Task Promote_GoiTraPhiHetHanDungHomNay_VanDuocDayTin()
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddPaidPlan(CompanyId, SubscriptionPlan.BUSINESS, DateTime.Today);
        LoginAs(OwnerUserId);

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("URGENT_7_DAYS")), CancellationToken.None);

        result.IsUrgent.Should().BeTrue();
    }

    [Fact]
    public async Task Promote_TinKhan7NgayChuaTungDay_DatHanTuBayGio()
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddPaidPlan(CompanyId);
        LoginAs(OwnerUserId);

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("urgent_7_days")), CancellationToken.None);

        result.JobId.Should().Be(1);
        result.PackageType.Should().Be("URGENT_7_DAYS");
        result.IsUrgent.Should().BeTrue();
        result.UrgentUntil.Should().BeCloseTo(DateTime.Now.AddDays(7), TimeSpan.FromSeconds(10));
        result.IsFeatured.Should().BeFalse();
        result.FeaturedUntil.Should().BeNull();
        result.Message.Should().Contain("#1").And.Contain("URGENT_7_DAYS");

        var saved = Reload(1);
        saved.IsUrgent.Should().BeTrue();
        saved.UrgentUntil.Should().BeCloseTo(DateTime.Now.AddDays(7), TimeSpan.FromSeconds(10));
        saved.PriorityOrder.Should().Be(0);

        var log = _context.LogActivities.Single();
        log.ModuleName.Should().Be("Job");
        log.Action.Should().Be("PROMOTE");
        log.UserId.Should().Be(OwnerUserId);
        log.AfterValue.Should().Contain("Package: URGENT_7_DAYS");
    }

    [Fact]
    public async Task Promote_KhongChonGoi_MacDinhTinKhan7Ngay()
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddPaidPlan(CompanyId);
        LoginAs(OwnerUserId);

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto(null!)), CancellationToken.None);

        result.PackageType.Should().Be("URGENT_7_DAYS");
        result.IsUrgent.Should().BeTrue();
        result.IsFeatured.Should().BeFalse();
    }

    [Fact]
    public async Task Promote_TinKhanDangConHan_CongDonThemBayNgay()
    {
        var urgentUntil = DateTime.Now.AddDays(3);
        var job = AddJob(1, JobStatus.PUBLISHED);
        job.IsUrgent = true;
        job.UrgentUntil = urgentUntil;
        _context.SaveChanges();
        AddPaidPlan(CompanyId);
        LoginAs(OwnerUserId);

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("URGENT_7_DAYS")), CancellationToken.None);

        result.UrgentUntil.Should().Be(urgentUntil.AddDays(7));
    }

    [Fact]
    public async Task Promote_TinKhanDaHetHan_TinhLaiTuBayGio()
    {
        var job = AddJob(1, JobStatus.PUBLISHED);
        job.IsUrgent = true;
        job.UrgentUntil = DateTime.Now.AddDays(-5);
        _context.SaveChanges();
        AddPaidPlan(CompanyId);
        LoginAs(OwnerUserId);

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("URGENT_7_DAYS")), CancellationToken.None);

        result.UrgentUntil.Should().BeCloseTo(DateTime.Now.AddDays(7), TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(25, 25)] // ưu tiên cao hơn giữ nguyên
    public async Task Promote_TinNoiBat14Ngay_DatHanVaNangUuTien(int priorityBefore, int priorityAfter)
    {
        var job = AddJob(1, JobStatus.PUBLISHED);
        job.PriorityOrder = priorityBefore;
        _context.SaveChanges();
        AddPaidPlan(CompanyId);
        LoginAs(ColleagueUserId); // NTD cùng công ty cũng được đẩy tin của công ty

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("FEATURED_14_DAYS")), CancellationToken.None);

        result.IsFeatured.Should().BeTrue();
        result.FeaturedUntil.Should().BeCloseTo(DateTime.Now.AddDays(14), TimeSpan.FromSeconds(10));
        result.IsUrgent.Should().BeFalse();
        Reload(1).PriorityOrder.Should().Be(priorityAfter);
    }

    [Fact]
    public async Task Promote_TinNoiBatDangConHan_CongDonMuoiBonNgay()
    {
        var featuredUntil = DateTime.Now.AddDays(2);
        var job = AddJob(1, JobStatus.PUBLISHED);
        job.IsFeatured = true;
        job.FeaturedUntil = featuredUntil;
        _context.SaveChanges();
        AddPaidPlan(CompanyId);
        LoginAs(OwnerUserId);

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("FEATURED_14_DAYS")), CancellationToken.None);

        result.FeaturedUntil.Should().Be(featuredUntil.AddDays(14));
    }

    [Fact]
    public async Task Promote_GoiComboVip_BatCaNoiBatVaKhan30Ngay()
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddPaidPlan(CompanyId);
        LoginAs(OwnerUserId);

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("COMBO_VIP_30_DAYS")), CancellationToken.None);

        result.IsFeatured.Should().BeTrue();
        result.IsUrgent.Should().BeTrue();
        result.FeaturedUntil.Should().BeCloseTo(DateTime.Now.AddDays(30), TimeSpan.FromSeconds(10));
        result.UrgentUntil.Should().BeCloseTo(DateTime.Now.AddDays(30), TimeSpan.FromSeconds(10));
        Reload(1).PriorityOrder.Should().Be(50);
    }

    [Fact]
    public async Task Promote_ComboVipKhiDangConHan_CongDonBaMuoiNgayChoCaHai()
    {
        var featuredUntil = DateTime.Now.AddDays(4);
        var urgentUntil = DateTime.Now.AddDays(6);
        var job = AddJob(1, JobStatus.PUBLISHED);
        job.IsFeatured = true;
        job.FeaturedUntil = featuredUntil;
        job.IsUrgent = true;
        job.UrgentUntil = urgentUntil;
        job.PriorityOrder = 70;
        _context.SaveChanges();
        AddPaidPlan(CompanyId);
        LoginAs(OwnerUserId);

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("COMBO_VIP_30_DAYS")), CancellationToken.None);

        result.FeaturedUntil.Should().Be(featuredUntil.AddDays(30));
        result.UrgentUntil.Should().Be(urgentUntil.AddDays(30));
        Reload(1).PriorityOrder.Should().Be(70);
    }

    [Fact]
    public async Task Promote_AdminKhongCanGoiTraPhi_DayTinThanhCong()
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(0, isAdmin: true); // ví dụ tác vụ hệ thống chạy với quyền Admin

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("FEATURED_14_DAYS")), CancellationToken.None);

        result.IsFeatured.Should().BeTrue();
        _context.LogActivities.Single().UserId.Should().BeNull();
    }

    // ==================== UpdateJob ====================

    private UpdateJobCommandHandler UpdateHandler() => new(_context, _currentUser);

    private static UpdateJobCommand UpdateCmd(int id, string title = "Job 1", string description = "Mô tả gốc", string requirements = "Yêu cầu gốc") =>
        new(id, title, description, requirements, "Thưởng", 10_000_000, 20_000_000, "Hà Nội", DateTime.Today.AddDays(20));

    [Fact]
    public async Task Update_TinKhongTonTai_NemNotFound()
    {
        LoginAs(OwnerUserId);

        var act = () => UpdateHandler().Handle(UpdateCmd(404), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
    }

    [Theory]
    [InlineData(OtherUserId)]
    [InlineData(ColleagueUserId)] // cùng công ty nhưng không phải người đăng
    [InlineData(5555)]
    public async Task Update_KhongPhaiNguoiDang_NemForbidden(int userId)
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(userId);

        var act = () => UpdateHandler().Handle(UpdateCmd(1, title: "Bị sửa"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("JOB_FORBIDDEN_MODIFICATION");
        Reload(1).Title.Should().Be("Job 1");
    }

    [Theory]
    [InlineData("Tiêu đề mới", "Mô tả gốc", "Yêu cầu gốc")]
    [InlineData("Job 1", "Mô tả mới", "Yêu cầu gốc")]
    [InlineData("Job 1", "Mô tả gốc", "Yêu cầu mới")]
    public async Task Update_ChuTinSuaNoiDungTinDaDang_ChuyenVeChoDuyet(string title, string description, string requirements)
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(OwnerUserId);

        await UpdateHandler().Handle(UpdateCmd(1, title, description, requirements), CancellationToken.None);

        var saved = Reload(1);
        saved.Status.Should().Be(JobStatus.PENDING_REVIEW);
        saved.ModerationStatus.Should().Be("PENDING_REVIEW");
        saved.Title.Should().Be(title);
        saved.Description.Should().Be(description);
        saved.Requirements.Should().Be(requirements);
    }

    [Fact]
    public async Task Update_ChuTinSuaNoiDungTinTamDung_ChuyenVeChoDuyet()
    {
        var job = AddJob(1, JobStatus.PAUSED);
        job.ModerationStatus = "APPROVED";
        _context.SaveChanges();
        LoginAs(OwnerUserId);

        await UpdateHandler().Handle(UpdateCmd(1, title: "Tiêu đề sửa khi tạm dừng"), CancellationToken.None);

        var saved = Reload(1);
        saved.Status.Should().Be(JobStatus.PENDING_REVIEW);
        saved.ModerationStatus.Should().Be("PENDING_REVIEW");
        saved.Title.Should().Be("Tiêu đề sửa khi tạm dừng");
    }

    [Fact]
    public async Task Update_ChuTinChiSuaLuongVaHanNop_GiuTrangThaiDaDang()
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(OwnerUserId);

        await UpdateHandler().Handle(UpdateCmd(1), CancellationToken.None);

        var saved = Reload(1);
        saved.Status.Should().Be(JobStatus.PUBLISHED);
        saved.ModerationStatus.Should().Be("APPROVED");
        saved.SalaryFrom.Should().Be(10_000_000);
        saved.SalaryTo.Should().Be(20_000_000);
        saved.Benefits.Should().Be("Thưởng");
        saved.ExpiredAt.Should().Be(DateTime.Today.AddDays(20));
    }

    [Fact]
    public async Task Update_AdminSuaNoiDungTinDaDang_KhongPhaiDuyetLai()
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(AdminUserId, isAdmin: true);

        await UpdateHandler().Handle(UpdateCmd(1, title: "Admin chỉnh tiêu đề"), CancellationToken.None);

        var saved = Reload(1);
        saved.Status.Should().Be(JobStatus.PUBLISHED);
        saved.Title.Should().Be("Admin chỉnh tiêu đề");
    }

    [Fact]
    public async Task Update_SuaNoiDungTinNhap_GiuTrangThaiNhap()
    {
        AddJob(1, JobStatus.DRAFT);
        LoginAs(OwnerUserId);

        await UpdateHandler().Handle(UpdateCmd(1, title: "Nháp mới"), CancellationToken.None);

        Reload(1).Status.Should().Be(JobStatus.DRAFT);
    }

    [Fact]
    public async Task Update_DayDuTruongTuyChon_GhiDeTatCa()
    {
        AddJob(1, JobStatus.DRAFT);
        LoginAs(OwnerUserId);
        var cmd = UpdateCmd(1) with
        {
            City = "Thành phố bất kỳ",
            ProvinceCode = "da-nang",
            Department = "Kỹ thuật",
            Category = "Ngành tự đặt",
            CategoryCode = "ma-tu-dat",
            EmploymentType = "Part-time",
            District = "Hải Châu",
            Office = "Tầng 5",
            Country = "JAPAN",
            ExperienceLevel = "Senior",
            ExperienceYearsMin = 5,
            Education = "Đại học",
            ProbationDuration = "2 tháng",
            Openings = 3,
            WorkMode = "remote",
            SalaryType = "range"
        };

        await UpdateHandler().Handle(cmd, CancellationToken.None);

        var saved = Reload(1);
        saved.City.Should().Be("Thành phố bất kỳ");
        saved.ProvinceCode.Should().Be("da-nang"); // mã gửi lên được ưu tiên hơn suy từ City
        saved.Department.Should().Be("Kỹ thuật");
        saved.Category.Should().Be("Ngành tự đặt");
        saved.CategoryCode.Should().Be("ma-tu-dat");
        saved.EmploymentType.Should().Be("Part-time");
        saved.District.Should().Be("Hải Châu");
        saved.Office.Should().Be("Tầng 5");
        saved.Country.Should().Be("JAPAN");
        saved.ExperienceLevel.Should().Be("Senior");
        saved.ExperienceYearsMin.Should().Be(5);
        saved.Education.Should().Be("Đại học");
        saved.ProbationDuration.Should().Be("2 tháng");
        saved.Openings.Should().Be(3);
        saved.WorkMode.Should().Be(WorkMode.REMOTE);
        saved.SalaryType.Should().Be(SalaryType.RANGE);
    }

    [Fact]
    public async Task Update_KhongGuiMaTinhVaMaNganh_TuSuyRaTuTen()
    {
        AddJob(1, JobStatus.DRAFT);
        LoginAs(OwnerUserId);
        var cmd = UpdateCmd(1) with { City = "Hà Nội", Category = "Công nghệ thông tin" };

        await UpdateHandler().Handle(cmd, CancellationToken.None);

        var saved = Reload(1);
        saved.ProvinceCode.Should().Be("ha-noi");
        saved.Category.Should().Be("Công nghệ thông tin");
        saved.CategoryCode.Should().Be("cong-nghe-thong-tin");
    }

    [Fact]
    public async Task Update_ChiGuiMaNganhKhongGuiTenNganh_ChiCapNhatMaNganh()
    {
        var job = AddJob(1, JobStatus.DRAFT);
        job.Category = "Ngành cũ";
        _context.SaveChanges();
        LoginAs(OwnerUserId);

        await UpdateHandler().Handle(UpdateCmd(1) with { CategoryCode = "marketing-truyen-thong" }, CancellationToken.None);

        var saved = Reload(1);
        saved.Category.Should().Be("Ngành cũ");
        saved.CategoryCode.Should().Be("marketing-truyen-thong");
    }

    [Fact]
    public async Task Update_TruongTuyChonTrongHoacKhongHopLe_GiuGiaTriCu()
    {
        var job = AddJob(1, JobStatus.DRAFT);
        job.Department = "Phòng cũ";
        job.Category = "Ngành cũ";
        job.CategoryCode = "ma-cu";
        job.EmploymentType = "Full-time";
        job.District = "Quận cũ";
        job.Office = "VP cũ";
        job.Country = "VIETNAM";
        job.ExperienceLevel = "Junior";
        job.ExperienceYearsMin = 1;
        job.Education = "Cao đẳng";
        job.ProbationDuration = "1 tháng";
        job.Openings = 2;
        job.WorkMode = WorkMode.HYBRID;
        job.SalaryType = SalaryType.FIXED;
        _context.SaveChanges();
        LoginAs(OwnerUserId);
        var cmd = UpdateCmd(1) with
        {
            Department = " ",
            Category = "",
            CategoryCode = null,
            EmploymentType = " ",
            Openings = 0,          // số lượng <= 0 bị bỏ qua
            WorkMode = "ngoai-hanh-tinh",
            SalaryType = "khong-ro"
        };

        await UpdateHandler().Handle(cmd, CancellationToken.None);

        var saved = Reload(1);
        saved.Department.Should().Be("Phòng cũ");
        saved.Category.Should().Be("Ngành cũ");
        saved.CategoryCode.Should().Be("ma-cu");
        saved.EmploymentType.Should().Be("Full-time");
        saved.District.Should().Be("Quận cũ");
        saved.Office.Should().Be("VP cũ");
        saved.Country.Should().Be("VIETNAM");
        saved.ExperienceLevel.Should().Be("Junior");
        saved.ExperienceYearsMin.Should().Be(1);
        saved.Education.Should().Be("Cao đẳng");
        saved.ProbationDuration.Should().Be("1 tháng");
        saved.Openings.Should().Be(2);
        saved.WorkMode.Should().Be(WorkMode.HYBRID);
        saved.SalaryType.Should().Be(SalaryType.FIXED);
    }

    // ==================== UpdateJobValidator ====================

    private static UpdateJobCommand ValidUpdate() =>
        new(1, "Kỹ sư phần mềm", "Mô tả", "Yêu cầu", null, 10_000_000, 20_000_000, "Hà Nội", DateTime.Today.AddDays(30));

    [Fact]
    public void UpdateValidator_DuLieuHopLe_KhongLoi()
    {
        new UpdateJobValidator().Validate(ValidUpdate()).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]   // hôm nay
    [InlineData(90)]  // biên trên
    public void UpdateValidator_HanNopTrongKhoangChoPhep_HopLe(int days)
    {
        new UpdateJobValidator().Validate(ValidUpdate() with { ExpiredAt = DateTime.Today.AddDays(days).AddHours(23) })
            .IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(91)]
    public void UpdateValidator_HanNopNgoaiKhoang_CoLoi(int days)
    {
        var result = new UpdateJobValidator().Validate(ValidUpdate() with { ExpiredAt = DateTime.Today.AddDays(days) });

        result.Errors.Should().ContainSingle(e => e.PropertyName == "ExpiredAt");
    }

    [Fact]
    public void UpdateValidator_TruongBatBuocTrong_CoLoiTungTruong()
    {
        var result = new UpdateJobValidator().Validate(ValidUpdate() with { Title = "", Description = "", Requirements = "", City = "" });

        result.Errors.Select(e => e.PropertyName).Should().BeEquivalentTo(new[] { "Title", "Description", "Requirements", "City" });
    }

    [Fact]
    public void UpdateValidator_TieuDeVaThanhPhoQuaDai_CoLoi()
    {
        var result = new UpdateJobValidator().Validate(ValidUpdate() with { Title = new string('a', 151), City = new string('b', 51) });

        result.Errors.Should().Contain(e => e.PropertyName == "Title" && e.ErrorMessage == "Tiêu đề không quá 150 ký tự.");
        result.Errors.Should().Contain(e => e.PropertyName == "City" && e.ErrorMessage == "Thành phố không quá 50 ký tự.");
    }

    [Fact]
    public void UpdateValidator_TieuDeDung150KyTu_HopLe()
    {
        new UpdateJobValidator().Validate(ValidUpdate() with { Title = new string('a', 150), City = new string('b', 50) })
            .IsValid.Should().BeTrue();
    }

    [Fact]
    public void UpdateValidator_LuongTuLonHonLuongDen_CoLoi()
    {
        var result = new UpdateJobValidator().Validate(ValidUpdate() with { SalaryFrom = 30_000_000, SalaryTo = 20_000_000 });

        result.Errors.Should().ContainSingle(e => e.ErrorMessage == "Lương tối thiểu không được lớn hơn lương tối đa.");
    }

    // JOB-UT-045 [BUG-JOB-03]
    [Fact]
    public void UpdateValidator_LuongTuAmKhongCoLuongDen_CoLoi()
    {
        var result = new UpdateJobValidator().Validate(ValidUpdate() with { SalaryFrom = -5, SalaryTo = null });

        result.Errors.Should().ContainSingle(e => e.PropertyName == "SalaryFrom" && e.ErrorMessage == "Lương tối thiểu phải >= 0.");
    }

    [Fact]
    public void UpdateValidator_LuongAm_CoLoi()
    {
        var result = new UpdateJobValidator().Validate(ValidUpdate() with { SalaryFrom = -1, SalaryTo = -1 });

        result.Errors.Should().Contain(e => e.PropertyName == "SalaryFrom" && e.ErrorMessage == "Lương tối thiểu phải >= 0.");
        result.Errors.Should().Contain(e => e.PropertyName == "SalaryTo" && e.ErrorMessage == "Lương tối đa phải >= 0.");
    }

    [Fact]
    public void UpdateValidator_KhongCongBoLuong_HopLe()
    {
        new UpdateJobValidator().Validate(ValidUpdate() with { SalaryFrom = null, SalaryTo = null }).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(-2, false)]
    [InlineData(1, true)]
    [InlineData(null, true)]
    public void UpdateValidator_SoLuongTuyen_KiemTraLonHon0(int? openings, bool valid)
    {
        new UpdateJobValidator().Validate(ValidUpdate() with { Openings = openings }).IsValid.Should().Be(valid);
    }

    // ==================== DeleteJob ====================

    private DeleteJobCommandHandler DeleteHandler() => new(_context, _currentUser);

    [Fact]
    public async Task Delete_TinKhongTonTai_NemNotFound()
    {
        LoginAs(OwnerUserId);

        var act = () => DeleteHandler().Handle(new DeleteJobCommand(404), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
    }

    [Theory]
    [InlineData(OtherUserId)]
    [InlineData(5555)]
    public async Task Delete_KhongPhaiNguoiDang_NemForbidden(int userId)
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(userId);

        var act = () => DeleteHandler().Handle(new DeleteJobCommand(1), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("JOB_FORBIDDEN_MODIFICATION");
        Reload(1).DeletedAt.Should().BeNull();
    }

    [Fact]
    public async Task Delete_TinDaCoHoSoUngTuyen_NemBadRequestVaKhongXoa()
    {
        AddJob(1, JobStatus.PUBLISHED);
        _context.Applications.Add(new ApplicationEntity { Id = 1, JobId = 1, CandidateId = 500, CandidateCvId = 1 });
        _context.SaveChanges();
        LoginAs(OwnerUserId);

        var act = () => DeleteHandler().Handle(new DeleteJobCommand(1), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("JOB_HAS_APPLICATIONS");
        var saved = Reload(1);
        saved.DeletedAt.Should().BeNull();
        saved.Status.Should().Be(JobStatus.PUBLISHED);
    }

    [Fact]
    public async Task Delete_ChuTinXoaTinChuaCoHoSo_XoaMemVaDongTin()
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddJob(2, JobStatus.PUBLISHED);
        _context.Applications.Add(new ApplicationEntity { Id = 1, JobId = 2, CandidateId = 500, CandidateCvId = 1 }); // hồ sơ của tin khác
        _context.SaveChanges();
        LoginAs(OwnerUserId);

        var result = await DeleteHandler().Handle(new DeleteJobCommand(1), CancellationToken.None);

        result.Should().BeTrue();
        var saved = Reload(1);
        saved.Status.Should().Be(JobStatus.CLOSED);
        saved.DeletedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));
        saved.DeletedBy.Should().Be(OwnerUserId);
        _context.Jobs.Any(j => j.Id == 1).Should().BeFalse(); // bộ lọc xoá mềm ẩn tin khỏi truy vấn thường
    }

    [Fact]
    public async Task Delete_AdminXoaTinCongTyKhac_ThanhCong()
    {
        AddJob(1, JobStatus.DRAFT, companyId: OtherCompanyId, employerId: 20);
        LoginAs(AdminUserId, isAdmin: true);

        await DeleteHandler().Handle(new DeleteJobCommand(1), CancellationToken.None);

        var saved = Reload(1);
        saved.DeletedAt.Should().NotBeNull();
        saved.DeletedBy.Should().Be(AdminUserId);
    }

    // ==================== CreateJob (các nhánh còn thiếu) ====================

    private static CreateJobCommand CreateCmd() => new(
        Title: "Kỹ sư .NET",
        Description: "Mô tả",
        Requirements: "Yêu cầu",
        Benefits: null,
        SalaryFrom: 10_000_000,
        SalaryTo: 20_000_000,
        City: "Hà Nội",
        ExpiredAt: DateTime.Today.AddDays(30));

    [Fact]
    public async Task Create_ChuaDangNhap_NemForbiddenUnauthorized()
    {
        LoginAs(0);
        var handler = new CreateJobCommandHandler(_context, _currentUser, Substitute.For<IFraudScannerService>());

        var act = () => handler.Handle(CreateCmd(), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("UNAUTHORIZED");
        _context.Jobs.Should().BeEmpty();
    }

    [Fact]
    public async Task Create_KhongCoHoSoNhaTuyenDung_NemForbiddenChuaKichHoat()
    {
        LoginAs(5555);
        var handler = new CreateJobCommandHandler(_context, _currentUser, Substitute.For<IFraudScannerService>());

        var act = () => handler.Handle(CreateCmd(), CancellationToken.None);

        var ex = (await act.Should().ThrowAsync<ForbiddenException>()).Which;
        ex.Code.Should().Be("JOB_EMPLOYER_NOT_ACTIVE");
        ex.Message.Should().Be("Tài khoản nhà tuyển dụng chưa kích hoạt.");
    }

    private IFraudScannerService Scanner(int riskScore = 0, params string[] flags)
    {
        var scanner = Substitute.For<IFraudScannerService>();
        scanner.ScanJob(default!, default!, default!, default, default, default, default)
            .ReturnsForAnyArgs(new FraudScanResult { RiskScore = riskScore, DetectedFlags = flags.ToList() });
        return scanner;
    }

    private Job SingleCreatedJob() => _context.Jobs.AsNoTracking().Single();

    // JOB-UT-004
    [Fact]
    public async Task Create_NhaTuyenDungChuaGanCongTy_NemForbidden()
    {
        _context.Users.Add(new User { Id = 400, Email = "nocompany@mail.vn" });
        _context.Employers.Add(new Employer { Id = 40, UserId = 400, CompanyId = null });
        _context.SaveChanges();
        LoginAs(400);
        var handler = new CreateJobCommandHandler(_context, _currentUser, Scanner());

        var act = () => handler.Handle(CreateCmd(), CancellationToken.None);

        var ex = (await act.Should().ThrowAsync<ForbiddenException>()).Which;
        ex.Code.Should().Be("JOB_EMPLOYER_NOT_ACTIVE");
        ex.Message.Should().Be("Tài khoản doanh nghiệp chưa được duyệt (VERIFIED).");
        _context.Jobs.Should().BeEmpty();
    }

    // JOB-UT-007
    [Fact]
    public async Task Create_GoiDaDayHanMucTinMo_NemPlanLimit()
    {
        // Gói FREE: tối đa 3 tin đang mở
        AddJob(1, JobStatus.PUBLISHED);
        AddJob(2, JobStatus.PENDING_REVIEW);
        AddJob(3, JobStatus.PAUSED);
        LoginAs(OwnerUserId);
        var scanner = Scanner();
        var handler = new CreateJobCommandHandler(_context, _currentUser, scanner);

        var act = () => handler.Handle(CreateCmd(), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("PLAN_JOB_LIMIT_REACHED");
        _context.Jobs.Count().Should().Be(3);
        scanner.DidNotReceiveWithAnyArgs().ScanJob(default!, default!, default!, default, default, default, default);
    }

    // JOB-UT-008
    [Fact]
    public async Task Create_QuetGianLanRuiRoCao_TuChoiVaGanCoRuiRo()
    {
        LoginAs(OwnerUserId);
        var handler = new CreateJobCommandHandler(_context, _currentUser, Scanner(85, "A", "B"));

        await handler.Handle(CreateCmd(), CancellationToken.None);

        var job = SingleCreatedJob();
        job.Status.Should().Be(JobStatus.REJECTED);
        job.ModerationStatus.Should().Be("FLAGGED_RISK");
        job.RiskScore.Should().Be(85);
        job.FraudWarningFlags.Should().Be("A, B");
    }

    // JOB-UT-009
    [Theory]
    [InlineData(0, "APPROVED")]
    [InlineData(20, "PENDING_REVIEW")]
    public async Task Create_RuiRoThapLonHon0_ChoDuyetVaDanhDauCanXem(int riskScore, string moderationStatus)
    {
        LoginAs(OwnerUserId);
        var handler = new CreateJobCommandHandler(_context, _currentUser, Scanner(riskScore));

        await handler.Handle(CreateCmd(), CancellationToken.None);

        var job = SingleCreatedJob();
        job.Status.Should().Be(JobStatus.PENDING_REVIEW);
        job.ModerationStatus.Should().Be(moderationStatus);
        job.RiskScore.Should().Be(riskScore);
        job.FraudWarningFlags.Should().BeNull();
    }

    // JOB-UT-010
    [Fact]
    public async Task Create_CheDoVaLoaiLuongKhongHopLe_MacDinhOnsiteVaThoaThuan()
    {
        LoginAs(OwnerUserId);
        var handler = new CreateJobCommandHandler(_context, _currentUser, Scanner());

        await handler.Handle(CreateCmd() with { WorkMode = "abc", SalaryType = null }, CancellationToken.None);

        var job = SingleCreatedJob();
        job.WorkMode.Should().Be(WorkMode.ONSITE);
        job.SalaryType.Should().Be(SalaryType.NEGOTIABLE);
    }

    // JOB-UT-011
    [Theory]
    [InlineData(null, null, "ha-noi", "cong-nghe-thong-tin")]
    [InlineData("da-nang", "ke-toan-kiem-toan", "da-nang", "ke-toan-kiem-toan")] // có gửi mã -> giữ mã gửi lên
    public async Task Create_KhongGuiMaTinhVaMaNganh_TuSuyRaTuTen(string? provinceCode, string? categoryCode, string expectedProvince, string expectedCategory)
    {
        LoginAs(OwnerUserId);
        var handler = new CreateJobCommandHandler(_context, _currentUser, Scanner());

        await handler.Handle(CreateCmd() with
        {
            City = "Hà Nội",
            Category = "IT / Phần mềm",
            ProvinceCode = provinceCode,
            CategoryCode = categoryCode
        }, CancellationToken.None);

        var job = SingleCreatedJob();
        job.ProvinceCode.Should().Be(expectedProvince);
        job.CategoryCode.Should().Be(expectedCategory);
    }

    // JOB-UT-012
    [Fact]
    public async Task Create_ThieuTruongTuyChon_DungGiaTriMacDinh()
    {
        LoginAs(OwnerUserId);
        var handler = new CreateJobCommandHandler(_context, _currentUser, Scanner());

        await handler.Handle(CreateCmd() with
        {
            Category = null,
            EmploymentType = null,
            Country = null,
            ExperienceLevel = null,
            Openings = null
        }, CancellationToken.None);

        var job = SingleCreatedJob();
        job.Category.Should().Be("");
        job.EmploymentType.Should().Be("Full-time");
        job.Country.Should().Be("VIETNAM");
        job.ExperienceLevel.Should().Be("");
        job.Openings.Should().Be(1);
    }

    // JOB-UT-034
    [Fact]
    public async Task Update_TinDaXoaMem_NemNotFound()
    {
        var job = AddJob(1, JobStatus.PUBLISHED);
        job.DeletedAt = DateTime.Now;
        _context.SaveChanges();
        LoginAs(OwnerUserId);

        var act = () => UpdateHandler().Handle(UpdateCmd(1, title: "Tiêu đề mới"), CancellationToken.None);

        (await act.Should().ThrowAsync<NotFoundException>()).Which.Code.Should().Be("JOB_NOT_FOUND");
        Reload(1).Title.Should().Be("Job 1");
    }

    // JOB-UT-051
    [Fact]
    public async Task Delete_DongNghiepCungCongTyKhongPhaiNguoiDang_NemForbidden()
    {
        AddJob(1, JobStatus.PUBLISHED);
        LoginAs(ColleagueUserId);

        var act = () => DeleteHandler().Handle(new DeleteJobCommand(1), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("JOB_FORBIDDEN_MODIFICATION");
        Reload(1).DeletedAt.Should().BeNull();
    }

    // JOB-UT-079
    [Theory]
    [InlineData("APPROVE", AdminUserId)]
    [InlineData("REJECT_LOCK", AdminUserId)]
    [InlineData("FLAG_RISK", AdminUserId)]
    [InlineData("APPROVE", 0)]
    [InlineData("REJECT_LOCK", 0)]
    [InlineData("FLAG_RISK", 0)]
    public async Task Moderate_HanhDongHopLe_GhiNhatKyKiemDuyet(string action, int userId)
    {
        AddJob(1, JobStatus.PENDING_REVIEW);
        LoginAs(userId, isAdmin: userId != 0);

        await ModerateHandler().Handle(new ModerateJobCommand(1, new ModerateJobRequest { Action = action, Note = "Ghi chú kiểm duyệt" }), CancellationToken.None);

        var log = _context.LogActivities.Should().ContainSingle().Subject;
        log.ModuleName.Should().Be("JobModeration");
        log.EntityId.Should().Be(1);
        log.Action.Should().Be($"MODERATE_{action}");
        log.UserId.Should().Be(userId == 0 ? null : userId);
        log.AfterValue.Should().Contain("Ghi chú kiểm duyệt");
    }

    // JOB-UT-096
    [Fact]
    public async Task Promote_DongNghiepCungCongTy_DuocDayTin()
    {
        AddJob(1, JobStatus.PUBLISHED); // người đăng là Employer 10
        AddPaidPlan(CompanyId);
        LoginAs(ColleagueUserId);

        var result = await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("URGENT_7_DAYS")), CancellationToken.None);

        result.JobId.Should().Be(1);
        result.IsUrgent.Should().BeTrue();
        Reload(1).IsUrgent.Should().BeTrue();
    }

    // JOB-UT-097
    [Fact]
    public async Task Promote_ThanhCong_GhiNhatKyPromote()
    {
        AddJob(1, JobStatus.PUBLISHED);
        AddPaidPlan(CompanyId);
        LoginAs(OwnerUserId);

        await PromoteHandler().Handle(new PromoteJobCommand(1, new PromoteJobDto("FEATURED_14_DAYS")), CancellationToken.None);

        var log = _context.LogActivities.Should().ContainSingle().Subject;
        log.ModuleName.Should().Be("Job");
        log.EntityId.Should().Be(1);
        log.Action.Should().Be("PROMOTE");
        log.UserId.Should().Be(OwnerUserId);
        log.AfterValue.Should().Contain("FEATURED_14_DAYS");
    }
}
