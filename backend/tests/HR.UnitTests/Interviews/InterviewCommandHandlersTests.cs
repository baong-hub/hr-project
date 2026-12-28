using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Interviews;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using static HR.UnitTests.Interviews.InterviewTestData;

namespace HR.UnitTests.Interviews;

public class InterviewCommandHandlersTests : IDisposable
{
    private readonly ApplicationDbContext _context = CreateContext();
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly IDateTimeProvider _dateTime = Substitute.For<IDateTimeProvider>();
    private readonly INotificationSender _notificationSender = Substitute.For<INotificationSender>();
    private readonly IEmailService _emailService = Substitute.For<IEmailService>();
    private readonly IZaloZnsService _zaloService = Substitute.For<IZaloZnsService>();

    public InterviewCommandHandlersTests()
    {
        _dateTime.Now.Returns(new DateTime(2026, 12, 1, 9, 0, 0));
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private ScheduleInterviewCommandHandler ScheduleHandler() =>
        new(_context, _currentUser, _dateTime, _notificationSender, _emailService, _zaloService);

    private static ScheduleInterviewCommand ScheduleCommand(int applicationId = AppId, string type = "ONLINE")
    {
        var start = DateTime.Now.AddDays(3);
        return new ScheduleInterviewCommand(applicationId, start, start.AddHours(1), type, "https://meet.example.com/xyz", "Mang theo laptop");
    }

    // ───────────── ScheduleInterview ─────────────

    [Fact]
    public async Task Schedule_KhiDonUngTuyenKhongTonTai_NemNotFound()
    {
        SeedRecruitment(_context);
        _currentUser.UserId.Returns(EmployerUserId);

        var act = () => ScheduleHandler().Handle(ScheduleCommand(applicationId: 12345), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData(ApplicationStatus.APPLIED)]
    [InlineData(ApplicationStatus.SCREENING)]
    [InlineData(ApplicationStatus.REJECTED)]
    public async Task Schedule_KhiDonChuaSoTuyen_NemBadRequest(ApplicationStatus status)
    {
        SeedRecruitment(_context, status);
        _currentUser.UserId.Returns(EmployerUserId);

        var act = () => ScheduleHandler().Handle(ScheduleCommand(), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INTERVIEW_INVALID_APPLICATION_STATUS");
        (await _context.Interviews.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Schedule_KhiNtdCongTyKhac_NemForbiddenVaKhongTaoLich()
    {
        SeedRecruitment(_context);
        _currentUser.UserId.Returns(OtherEmployerUserId);

        var act = () => ScheduleHandler().Handle(ScheduleCommand(), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        (await _context.Interviews.CountAsync()).Should().Be(0);
        await _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);
    }

    [Fact]
    public async Task Schedule_KhiHinhThucKhongHopLe_NemBadRequest()
    {
        SeedRecruitment(_context);
        _currentUser.UserId.Returns(EmployerUserId);

        var act = () => ScheduleHandler().Handle(ScheduleCommand(type: "VIDEO_CALL"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("VALIDATION_FAILED");
    }

    [Fact]
    public async Task Schedule_KhiHopLe_TaoVong1ChuyenDonSangInterviewVaGuiThongBao()
    {
        SeedRecruitment(_context);
        _currentUser.UserId.Returns(EmployerUserId);
        var command = ScheduleCommand();

        var result = await ScheduleHandler().Handle(command, CancellationToken.None);

        result.ApplicationId.Should().Be(AppId);
        result.Status.Should().Be("INTERVIEW_INVITATION");
        result.InterviewType.Should().Be("ONLINE");
        result.CompanyName.Should().Be("VNG Tech");
        result.CandidateEmail.Should().Be("candidate@example.com");
        result.EmployerName.Should().Be("Tran Thi HR");

        var saved = await _context.Interviews.SingleAsync();
        saved.RoundNumber.Should().Be(1);
        saved.RoundName.Should().Be("Vòng 1");
        saved.InterviewerId.Should().Be(EmployerId);
        saved.CreatedAt.Should().Be(_dateTime.Now);
        (await _context.Applications.FindAsync(AppId))!.Status.Should().Be(ApplicationStatus.INTERVIEW);

        await _notificationSender.Received(1).SendNotificationAsync(
            CandidateUserId, "Lời mời phỏng vấn mới", Arg.Any<string>(), NotificationType.INTERVIEW_INVITE, "/interviews", Arg.Any<CancellationToken>());
        await _emailService.Received(1).SendInterviewInvitationAsync(
            "candidate@example.com", "Le Van C", "Senior .NET Developer", "VNG Tech",
            command.StartTime, command.EndTime, "ONLINE", command.LocationOrLink, command.Notes, Arg.Any<CancellationToken>());
        await _zaloService.Received(1).SendInterviewInvitationZnsAsync(
            "0901234567", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Schedule_KhiDaCoMotVong_TaoVong2()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_COMPLETED);
        _currentUser.UserId.Returns(EmployerUserId);

        await ScheduleHandler().Handle(ScheduleCommand(), CancellationToken.None);

        var rounds = await _context.Interviews.Where(i => i.ApplicationId == AppId).OrderBy(i => i.RoundNumber).ToListAsync();
        rounds.Should().HaveCount(2);
        rounds[1].RoundNumber.Should().Be(2);
        rounds[1].RoundName.Should().Be("Vòng 2");
    }

    [Fact]
    public async Task Schedule_KhiNtdKhongCoTen_EmployerNameLaTenCongTy()
    {
        SeedRecruitment(_context, employerFullName: "");
        _currentUser.UserId.Returns(EmployerUserId);

        var result = await ScheduleHandler().Handle(ScheduleCommand(), CancellationToken.None);

        result.EmployerName.Should().Be("VNG Tech");
    }

    // ───────────── RespondInterview ─────────────

    private RespondInterviewCommandHandler RespondHandler() => new(_context, _currentUser, _notificationSender);

    [Fact]
    public async Task Respond_KhiLichKhongTonTai_NemNotFound()
    {
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => RespondHandler().Handle(new RespondInterviewCommand(12345, true, null), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Respond_KhiKhongPhaiUngVienDuocMoi_NemForbidden()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context);
        _currentUser.UserId.Returns(OtherCandidateUserId);

        var act = () => RespondHandler().Handle(new RespondInterviewCommand(InterviewId, true, null), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(InterviewStatus.INTERVIEW_INVITATION);
    }

    [Fact]
    public async Task Respond_KhiLoiMoiKhongConCho_NemBadRequest()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context, InterviewStatus.CANCELLED);
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => RespondHandler().Handle(new RespondInterviewCommand(InterviewId, true, null), CancellationToken.None);

        await act.Should().ThrowAsync<BadRequestException>();
    }

    [Fact]
    public async Task Respond_KhiChapNhan_ChuyenSangDaLenLich()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context);
        _currentUser.UserId.Returns(CandidateUserId);

        var result = await RespondHandler().Handle(new RespondInterviewCommand(InterviewId, true, null), CancellationToken.None);

        result.Should().BeTrue();
        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(InterviewStatus.INTERVIEW_SCHEDULED);
    }

    [Fact]
    public async Task Respond_KhiTuChoiCoLyDo_ChuyenDeclinedVaGhiLyDo()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context, notes: "Ghi chú cũ");
        _currentUser.UserId.Returns(CandidateUserId);

        await RespondHandler().Handle(new RespondInterviewCommand(InterviewId, false, "Trùng lịch công tác"), CancellationToken.None);

        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        interview.Status.Should().Be(InterviewStatus.DECLINED);
        interview.Notes.Should().StartWith("Ghi chú cũ").And.Contain("[Ứng viên từ chối] Trùng lịch công tác");
    }

    // ───────────── UpdateInterviewStatus ─────────────

    private UpdateInterviewStatusCommandHandler UpdateHandler() => new(_context, _currentUser, _notificationSender);

    [Fact]
    public async Task UpdateStatus_KhiLichKhongTonTai_NemNotFound()
    {
        var act = () => UpdateHandler().Handle(new UpdateInterviewStatusCommand(12345, "CANCELLED"), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData("accepted")]
    [InlineData("INTERVIEW_SCHEDULED")]
    public async Task UpdateStatus_UngVienXacNhanLoiMoi_ChuyenDaLenLich(string status)
    {
        SeedRecruitment(_context);
        SeedInterviews(_context);
        _currentUser.UserId.Returns(CandidateUserId);

        await UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, status), CancellationToken.None);

        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(InterviewStatus.INTERVIEW_SCHEDULED);
    }

    [Fact]
    public async Task UpdateStatus_UngVienTuChoiLichDaXacNhan_ChuyenDeclinedVaGhiLyDo()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        _currentUser.UserId.Returns(CandidateUserId);

        await UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, "DECLINED", "Đã nhận việc nơi khác"), CancellationToken.None);

        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        interview.Status.Should().Be(InterviewStatus.DECLINED);
        interview.Notes.Should().Contain("[Ứng viên từ chối] Đã nhận việc nơi khác");
    }

    [Theory]
    [InlineData(InterviewStatus.CANCELLED, "ACCEPTED")]
    [InlineData(InterviewStatus.INTERVIEW_COMPLETED, "DECLINED")]
    [InlineData(InterviewStatus.INTERVIEW_SCHEDULED, "ACCEPTED")]
    public async Task UpdateStatus_UngVienMoLaiLichKhongConCho_NemNotPending(InterviewStatus current, string requested)
    {
        SeedRecruitment(_context);
        SeedInterviews(_context, current);
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, requested), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INTERVIEW_NOT_PENDING");
        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(current);
    }

    [Fact]
    public async Task UpdateStatus_UngVienDatTrangThaiCuaNtd_NemInvalidStatus()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context);
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, "COMPLETED"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_STATUS");
    }

    [Fact]
    public async Task UpdateStatus_NtdCongTyKhac_NemForbidden()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context);
        _currentUser.UserId.Returns(OtherEmployerUserId);

        var act = () => UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, "CANCELLED"), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Theory]
    [InlineData("CANCELLED", InterviewStatus.CANCELLED)]
    [InlineData("completed", InterviewStatus.INTERVIEW_COMPLETED)]
    [InlineData("INTERVIEW_COMPLETED", InterviewStatus.INTERVIEW_COMPLETED)]
    [InlineData("ACCEPTED", InterviewStatus.INTERVIEW_SCHEDULED)]
    [InlineData("EVALUATION", InterviewStatus.EVALUATION)]
    public async Task UpdateStatus_NtdCungCongTy_CapNhatDungTrangThai(string requested, InterviewStatus expected)
    {
        SeedRecruitment(_context);
        SeedInterviews(_context);
        _currentUser.UserId.Returns(EmployerUserId);

        await UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, requested, "Ứng viên đến đúng giờ"), CancellationToken.None);

        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        interview.Status.Should().Be(expected);
        interview.Notes.Should().Contain("[Ghi chú] Ứng viên đến đúng giờ");
    }

    [Theory]
    [InlineData("FOO")]
    [InlineData("")]
    [InlineData("99")]
    public async Task UpdateStatus_NtdGuiTrangThaiLa_NemInvalidStatus(string requested)
    {
        SeedRecruitment(_context);
        SeedInterviews(_context);
        _currentUser.UserId.Returns(EmployerUserId);

        var act = () => UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, requested), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_STATUS");
    }

    [Fact]
    public async Task UpdateStatus_AdminKhongThuocCongTy_VanDuocHuy()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context);
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsAdmin.Returns(true);

        await UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, "CANCELLED"), CancellationToken.None);

        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(InterviewStatus.CANCELLED);
    }

    // ───────────── SubmitInterviewEvaluation ─────────────

    private SubmitInterviewEvaluationCommandHandler EvaluationHandler() =>
        new(_context, _currentUser, _notificationSender, _emailService);

    private static SubmitInterviewEvaluationCommand Evaluation(string result, int interviewId = InterviewId) =>
        new(interviewId, new CreateInterviewEvaluationDto(8, 9, 7, 10, 12, -1, result, "Ứng viên nắm vững kiến thức"));

    [Fact]
    public async Task Evaluate_KhiLichKhongTonTai_NemNotFound()
    {
        var act = () => EvaluationHandler().Handle(Evaluation("PASS", 12345), CancellationToken.None);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Evaluate_KhiNtdCongTyKhac_NemForbidden()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        _currentUser.UserId.Returns(OtherEmployerUserId);

        var act = () => EvaluationHandler().Handle(Evaluation("PASS"), CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenException>();
        (await _context.InterviewEvaluations.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Evaluate_KhiKetQuaKhongHopLe_NemInvalidResult()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        _currentUser.UserId.Returns(EmployerUserId);

        var act = () => EvaluationHandler().Handle(Evaluation("MAYBE"), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INVALID_RESULT");
    }

    [Fact]
    public async Task Evaluate_KhiDat_GioiHanDiem0Den10_TinhDiemTrungBinh_ChuyenDonSangOffer()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        _currentUser.UserId.Returns(EmployerUserId);

        var result = await EvaluationHandler().Handle(Evaluation("pass"), CancellationToken.None);

        // 12 bị giới hạn về 10, -1 về 0: (8 + 9 + 7 + 10 + 10 + 0) / 6 = 7.33 → làm tròn 7.3
        result.CultureFitScore.Should().Be(10);
        result.SalaryExpectationScore.Should().Be(0);
        result.OverallScore.Should().Be(7.3m);
        result.Result.Should().Be("PASS");

        (await _context.InterviewEvaluations.SingleAsync()).CreatedBy.Should().Be(EmployerUserId);
        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(InterviewStatus.INTERVIEW_COMPLETED);
        (await _context.Applications.FindAsync(AppId))!.Status.Should().Be(ApplicationStatus.OFFER);

        await _notificationSender.Received(1).SendNotificationAsync(
            CandidateUserId, Arg.Is<string>(t => t.Contains("vượt qua phỏng vấn")), Arg.Any<string>(),
            NotificationType.APPLICATION_STATUS, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _emailService.Received(1).SendApplicationStatusEmailAsync(
            "candidate@example.com", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), "OFFER", Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_KhiTruot_ChuyenDonSangRejectedVaGuiEmail()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        _currentUser.UserId.Returns(EmployerUserId);

        await EvaluationHandler().Handle(Evaluation("FAIL"), CancellationToken.None);

        (await _context.Applications.FindAsync(AppId))!.Status.Should().Be(ApplicationStatus.REJECTED);
        await _emailService.Received(1).SendApplicationStatusEmailAsync(
            "candidate@example.com", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), "REJECTED", Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Evaluate_KhiVaoVongSau_GiuTrangThaiDonVaThongBaoUngVien()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        _currentUser.UserId.Returns(EmployerUserId);

        await EvaluationHandler().Handle(Evaluation("NEXT_ROUND"), CancellationToken.None);

        (await _context.Applications.FindAsync(AppId))!.Status.Should().Be(ApplicationStatus.INTERVIEW);
        await _notificationSender.Received(1).SendNotificationAsync(
            CandidateUserId, Arg.Is<string>(t => t.Contains("Vòng tiếp theo")), Arg.Any<string>(),
            NotificationType.APPLICATION_STATUS, "/interviews", Arg.Any<CancellationToken>());
        await _emailService.DidNotReceiveWithAnyArgs().SendApplicationStatusEmailAsync(default!, default!, default!, default!, default!, default, default);
    }

    [Theory]
    [InlineData("FAIL", ApplicationStatus.HIRED)]
    [InlineData("PASS", ApplicationStatus.WITHDRAWN)]
    public async Task Evaluate_DanhGiaMuon_KhongDaoTrangThaiCuoiCuaDon(string result, ApplicationStatus finalStatus)
    {
        SeedRecruitment(_context, finalStatus);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        _currentUser.UserId.Returns(EmployerUserId);

        await EvaluationHandler().Handle(Evaluation(result), CancellationToken.None);

        (await _context.Applications.FindAsync(AppId))!.Status.Should().Be(finalStatus);
        await _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);
    }

    [Fact]
    public async Task Evaluate_SuperAdminKhongThuocCongTy_VanDuocDanhGia()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsSuperAdmin.Returns(true);

        var result = await EvaluationHandler().Handle(Evaluation("PASS"), CancellationToken.None);

        result.InterviewId.Should().Be(InterviewId);
        (await _context.InterviewEvaluations.CountAsync()).Should().Be(1);
    }

    // ───────────── Bổ sung ca biên (INT-UT-003, 005, 010, 011, 017, 033, 034, 043, 044, 045) ─────────────

    // INT-UT-003
    [Theory]
    [InlineData(ApplicationStatus.WITHDRAWN)]
    [InlineData(ApplicationStatus.OFFER)]
    [InlineData(ApplicationStatus.HIRED)]
    public async Task Schedule_KhiDonDaRutHoacDaChot_NemBadRequest(ApplicationStatus status)
    {
        SeedRecruitment(_context, status);
        _currentUser.UserId.Returns(EmployerUserId);

        var act = () => ScheduleHandler().Handle(ScheduleCommand(), CancellationToken.None);

        (await act.Should().ThrowAsync<BadRequestException>()).Which.Code.Should().Be("INTERVIEW_INVALID_APPLICATION_STATUS");
        (await _context.Interviews.CountAsync()).Should().Be(0);
        await _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);
    }

    // INT-UT-005
    [Theory]
    [InlineData(CandidateUserId)]
    [InlineData(StrangerUserId)]
    public async Task Schedule_KhiNguoiGoiKhongPhaiNtd_NemForbidden(int userId)
    {
        SeedRecruitment(_context);
        _currentUser.UserId.Returns(userId);

        var act = () => ScheduleHandler().Handle(ScheduleCommand(), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("INTERVIEW_FORBIDDEN");
        (await _context.Applications.AsNoTracking().SingleAsync(a => a.Id == AppId)).Status.Should().Be(ApplicationStatus.SHORTLISTED);
    }

    // INT-UT-010
    [Fact]
    public async Task Schedule_KhiUngVienKhongCoEmailVaSdt_ChiGuiThongBaoTrongHeThong()
    {
        SeedRecruitment(_context);
        var candidateUser = (await _context.Users.FindAsync(CandidateUserId))!;
        candidateUser.Email = "";
        candidateUser.Phone = null;
        candidateUser.PhoneNumber = null;
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(EmployerUserId);

        var result = await ScheduleHandler().Handle(ScheduleCommand(), CancellationToken.None);

        result.CandidateEmail.Should().Be("");
        (await _context.Interviews.CountAsync()).Should().Be(1);
        await _notificationSender.ReceivedWithAnyArgs(1).SendNotificationAsync(default, default!, default!, default, default, default);
        await _emailService.DidNotReceiveWithAnyArgs().SendInterviewInvitationAsync(
            default!, default!, default!, default!, default, default, default!, default, default, default);
        await _zaloService.DidNotReceiveWithAnyArgs().SendInterviewInvitationZnsAsync(
            default!, default!, default!, default!, default, default, default);
    }

    // INT-UT-011
    [Fact]
    public async Task Schedule_HinhThucChuThuong_LuuDungEnum()
    {
        SeedRecruitment(_context);
        _currentUser.UserId.Returns(EmployerUserId);

        var result = await ScheduleHandler().Handle(ScheduleCommand(type: "offline"), CancellationToken.None);

        (await _context.Interviews.SingleAsync()).InterviewType.Should().Be(InterviewType.OFFLINE);
        result.InterviewType.Should().Be("OFFLINE");
    }

    // INT-UT-017
    [Fact]
    public async Task Respond_KhiTuChoiKhongLyDo_ChuyenDeclinedGiuNguyenGhiChu()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context, notes: "Ghi chú cũ");
        _currentUser.UserId.Returns(CandidateUserId);

        await RespondHandler().Handle(new RespondInterviewCommand(InterviewId, false, null), CancellationToken.None);

        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        interview.Status.Should().Be(InterviewStatus.DECLINED);
        interview.Notes.Should().Be("Ghi chú cũ");
    }

    // INT-UT-033
    [Fact]
    public async Task UpdateStatus_NguoiKhongPhaiNtdKhongPhaiUngVien_NemForbidden()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context);
        _currentUser.UserId.Returns(StrangerUserId);
        _currentUser.IsAdmin.Returns(false);

        var act = () => UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, "COMPLETED"), CancellationToken.None);

        (await act.Should().ThrowAsync<ForbiddenException>()).Which.Code.Should().Be("INTERVIEW_FORBIDDEN");
        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(InterviewStatus.INTERVIEW_INVITATION);
    }

    // INT-UT-034
    [Fact]
    public async Task UpdateStatus_NtdKhongCoLyDo_KhongThayDoiGhiChu()
    {
        SeedRecruitment(_context);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED, notes: "Ghi chú cũ");
        _currentUser.UserId.Returns(EmployerUserId);

        await UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, "COMPLETED", null), CancellationToken.None);

        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        interview.Status.Should().Be(InterviewStatus.INTERVIEW_COMPLETED);
        interview.Notes.Should().Be("Ghi chú cũ");
    }

    // INT-UT-043
    [Fact]
    public async Task Evaluate_KetQuaChuThuong_ParseDuoc()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        _currentUser.UserId.Returns(EmployerUserId);

        var result = await EvaluationHandler().Handle(Evaluation("pass"), CancellationToken.None);

        result.Result.Should().Be("PASS");
        (await _context.InterviewEvaluations.SingleAsync()).Result.Should().Be(EvaluationResult.PASS);
    }

    // INT-UT-044
    [Fact]
    public async Task Evaluate_UngVienKhongCoEmail_ChiGuiThongBao()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        (await _context.Users.FindAsync(CandidateUserId))!.Email = "";
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(EmployerUserId);

        await EvaluationHandler().Handle(Evaluation("PASS"), CancellationToken.None);

        await _notificationSender.ReceivedWithAnyArgs(1).SendNotificationAsync(default, default!, default!, default, default, default);
        await _emailService.DidNotReceiveWithAnyArgs().SendApplicationStatusEmailAsync(default!, default!, default!, default!, default!, default, default);
    }

    // INT-UT-045
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public async Task Evaluate_DiemBienDung0Va10_KhongBiKep(int score)
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        _currentUser.UserId.Returns(EmployerUserId);

        var result = await EvaluationHandler().Handle(
            new SubmitInterviewEvaluationCommand(InterviewId, new CreateInterviewEvaluationDto(score, score, score, score, score, score, "NEXT_ROUND", null)),
            CancellationToken.None);

        result.TechnicalScore.Should().Be(score);
        result.SalaryExpectationScore.Should().Be(score);
        result.OverallScore.Should().Be(score);
        var saved = await _context.InterviewEvaluations.SingleAsync();
        new[] { saved.TechnicalScore, saved.CommunicationScore, saved.ProblemSolvingScore, saved.ExperienceScore, saved.CultureFitScore, saved.SalaryExpectationScore }
            .Should().AllBeEquivalentTo((decimal)score);
    }
}
