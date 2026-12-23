using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;
using static HR.UnitTests.Interviews.InterviewTestData;

namespace HR.UnitTests.Interviews;

/// <summary>INT-UT-085..087: InterviewReminderService — khung 2–2,5 giờ, chỉ nhắc 1 lần, nhắc cả người phỏng vấn [BR-03].</summary>
public class InterviewReminderServiceTests : IDisposable
{
    private readonly ApplicationDbContext _context = CreateContext();
    private readonly IEmailService _emailService = Substitute.For<IEmailService>();

    public InterviewReminderServiceTests()
    {
        SeedRecruitment(_context, ApplicationStatus.INTERVIEW);
        SeedInterviews(_context, InterviewStatus.INTERVIEW_SCHEDULED);
        // Lịch thứ hai (công ty khác) để ngoài khung nhắc
        var other = _context.Interviews.Find(OtherInterviewId)!;
        other.StartTime = DateTime.Now.AddDays(5);
        _context.SaveChanges();
        _emailService.SendEmailAsync(default!, default!, default!, default).ReturnsForAnyArgs(Task.FromResult(true));
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private InterviewReminderService Service() =>
        new(_context, _emailService, Substitute.For<ILogger<InterviewReminderService>>());

    private void SetUpInterview(Action<HR.Domain.Entities.Interview> change)
    {
        var interview = _context.Interviews.Find(InterviewId)!;
        interview.StartTime = DateTime.Now.AddHours(2).AddMinutes(15);
        interview.EndTime = interview.StartTime.AddHours(1);
        change(interview);
        _context.SaveChanges();
    }

    // INT-UT-085
    [Theory]
    [InlineData("reminded")]
    [InlineData("cancelled")]
    [InlineData("declined")]
    [InlineData("deleted")]
    public async Task Reminder_LichDaNhacHoacKhongConHieuLuc_KhongGuiLai(string kind)
    {
        SetUpInterview(i =>
        {
            switch (kind)
            {
                case "reminded": i.ReminderSentAt = DateTime.Now.AddMinutes(-5); break;
                case "cancelled": i.Status = InterviewStatus.CANCELLED; break;
                case "declined": i.Status = InterviewStatus.DECLINED; break;
                case "deleted": i.DeletedAt = DateTime.Now; break;
            }
        });

        var count = await Service().SendUpcomingInterviewRemindersAsync(CancellationToken.None);

        count.Should().Be(0);
        await _emailService.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    // INT-UT-086
    [Theory]
    [InlineData(-60)]  // đã qua
    [InlineData(180)]  // sau 3 giờ
    public async Task Reminder_LichNgoaiKhung2Den2Gio30_KhongGui(int minutesFromNow)
    {
        SetUpInterview(i =>
        {
            i.StartTime = DateTime.Now.AddMinutes(minutesFromNow);
            i.EndTime = i.StartTime.AddHours(1);
        });

        var count = await Service().SendUpcomingInterviewRemindersAsync(CancellationToken.None);

        count.Should().Be(0);
        await _emailService.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    // INT-UT-087
    [Fact]
    public async Task Reminder_CoEmailNguoiPhongVan_GuiCaHaiVaDanhDauDaNhac()
    {
        SetUpInterview(_ => { });

        var count = await Service().SendUpcomingInterviewRemindersAsync(CancellationToken.None);

        count.Should().Be(1);
        await _emailService.ReceivedWithAnyArgs(2).SendEmailAsync(default!, default!, default!, default);
        await _emailService.Received(1).SendEmailAsync("candidate@example.com", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _emailService.Received(1).SendEmailAsync("hr@vng.vn", Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        (await _context.Interviews.FindAsync(InterviewId))!.ReminderSentAt.Should().NotBeNull();
    }
}
