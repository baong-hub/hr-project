using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Application.Interviews;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;
using static HR.UnitTests.Interviews.InterviewTestData;

namespace HR.UnitTests.Interviews;

/// <summary>
/// BUG-FLOW-03: ứng viên xác nhận / từ chối lịch phỏng vấn (qua PATCH /respond hoặc PATCH /status)
/// phải báo cho nhà tuyển dụng đã lên lịch. Lỗi gửi thông báo không làm hỏng thao tác đã lưu.
/// </summary>
public class InterviewResponseNotificationTests : IDisposable
{
    private readonly ApplicationDbContext _context = CreateContext();
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();
    private readonly INotificationSender _notificationSender = Substitute.For<INotificationSender>();

    public InterviewResponseNotificationTests()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private RespondInterviewCommandHandler RespondHandler() => new(_context, _currentUser, _notificationSender);
    private UpdateInterviewStatusCommandHandler UpdateHandler() => new(_context, _currentUser, _notificationSender);

    private Task EmployerReceived(string title, Func<string, bool> content) =>
        _notificationSender.Received(1).SendNotificationAsync(
            EmployerUserId,
            title,
            Arg.Is<string>(c => content(c)),
            NotificationType.INTERVIEW_INVITE,
            "/interviews",
            Arg.Any<CancellationToken>());

    private Task NoNotification() =>
        _notificationSender.DidNotReceiveWithAnyArgs().SendNotificationAsync(default, default!, default!, default, default, default);

    [Fact]
    public async Task Respond_UngVienXacNhan_BaoNtdDaLenLich()
    {
        _currentUser.UserId.Returns(CandidateUserId);

        await RespondHandler().Handle(new RespondInterviewCommand(InterviewId, true, null), CancellationToken.None);

        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(InterviewStatus.INTERVIEW_SCHEDULED);
        await EmployerReceived("Ứng viên đã xác nhận lịch phỏng vấn",
            c => c.Contains("Le Van C") && c.Contains("Senior .NET Developer"));
    }

    [Fact]
    public async Task Respond_UngVienTuChoiCoLyDo_BaoNtdKemLyDo()
    {
        _currentUser.UserId.Returns(CandidateUserId);

        await RespondHandler().Handle(new RespondInterviewCommand(InterviewId, false, "Trùng lịch công tác"), CancellationToken.None);

        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(InterviewStatus.DECLINED);
        await EmployerReceived("Ứng viên đã từ chối lịch phỏng vấn",
            c => c.Contains("Senior .NET Developer") && c.Contains("Lý do: Trùng lịch công tác"));
    }

    [Fact]
    public async Task Respond_KhongPhaiUngVienDuocMoi_KhongGuiThongBao()
    {
        _currentUser.UserId.Returns(OtherCandidateUserId);

        var act = () => RespondHandler().Handle(new RespondInterviewCommand(InterviewId, true, null), CancellationToken.None);

        await act.Should().ThrowAsync<HR.Application.Common.Exceptions.ForbiddenException>();
        await NoNotification();
    }

    [Fact]
    public async Task Respond_GuiThongBaoLoi_VanLuuPhanHoi()
    {
        _currentUser.UserId.Returns(CandidateUserId);
        _notificationSender.SendNotificationAsync(default, default!, default!, default, default, default)
            .ReturnsForAnyArgs(Task.FromException(new InvalidOperationException("SignalR hỏng")));

        var result = await RespondHandler().Handle(new RespondInterviewCommand(InterviewId, true, null), CancellationToken.None);

        result.Should().BeTrue();
        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(InterviewStatus.INTERVIEW_SCHEDULED);
    }

    [Fact]
    public async Task Respond_LichCuKhongCoInterviewer_GuiNguoiDangTin()
    {
        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        interview.InterviewerId = 0;
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(CandidateUserId);

        await RespondHandler().Handle(new RespondInterviewCommand(InterviewId, true, null), CancellationToken.None);

        await EmployerReceived("Ứng viên đã xác nhận lịch phỏng vấn", _ => true);
    }

    [Theory]
    [InlineData("ACCEPTED", "Ứng viên đã xác nhận lịch phỏng vấn")]
    [InlineData("INTERVIEW_SCHEDULED", "Ứng viên đã xác nhận lịch phỏng vấn")]
    [InlineData("DECLINED", "Ứng viên đã từ chối lịch phỏng vấn")]
    public async Task UpdateStatus_UngVienPhanHoiQuaPatchStatus_BaoNtd(string status, string expectedTitle)
    {
        _currentUser.UserId.Returns(CandidateUserId);

        await UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, status, null), CancellationToken.None);

        await EmployerReceived(expectedTitle, c => c.Contains("Senior .NET Developer"));
    }

    [Fact]
    public async Task UpdateStatus_UngVienHuyLichDaXacNhan_BaoNtdTuChoi()
    {
        var interview = (await _context.Interviews.FindAsync(InterviewId))!;
        interview.Status = InterviewStatus.INTERVIEW_SCHEDULED;
        await _context.SaveChangesAsync();
        _currentUser.UserId.Returns(CandidateUserId);

        await UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, "DECLINED", "Ốm"), CancellationToken.None);

        await EmployerReceived("Ứng viên đã từ chối lịch phỏng vấn", c => c.Contains("Lý do: Ốm"));
    }

    [Fact]
    public async Task UpdateStatus_NtdTuDoiTrangThai_KhongTuBaoChinhMinh()
    {
        _currentUser.UserId.Returns(EmployerUserId);

        await UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, "CANCELLED", null), CancellationToken.None);

        (await _context.Interviews.FindAsync(InterviewId))!.Status.Should().Be(InterviewStatus.CANCELLED);
        await NoNotification();
    }

    [Fact]
    public async Task UpdateStatus_TrangThaiKhongHopLe_KhongGuiThongBao()
    {
        _currentUser.UserId.Returns(CandidateUserId);

        var act = () => UpdateHandler().Handle(new UpdateInterviewStatusCommand(InterviewId, "COMPLETED", null), CancellationToken.None);

        await act.Should().ThrowAsync<HR.Application.Common.Exceptions.BadRequestException>();
        await NoNotification();
    }
}
