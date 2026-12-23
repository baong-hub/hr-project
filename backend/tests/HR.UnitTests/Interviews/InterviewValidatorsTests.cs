using System;
using FluentAssertions;
using HR.Application.Interviews;
using Xunit;

namespace HR.UnitTests.Interviews;

public class InterviewValidatorsTests
{
    private readonly ScheduleInterviewValidator _scheduleValidator = new();
    private readonly RespondInterviewValidator _respondValidator = new();

    private static ScheduleInterviewCommand ValidSchedule()
    {
        var start = DateTime.UtcNow.AddDays(1);
        return new ScheduleInterviewCommand(50, start, start.AddHours(1), "ONLINE", "https://meet.example.com/abc", null);
    }

    [Theory]
    [InlineData("ONLINE")]
    [InlineData("OFFLINE")]
    [InlineData("PHONE")]
    public void Schedule_DuLieuHopLe_KhongCoLoi(string type)
    {
        _scheduleValidator.Validate(ValidSchedule() with { InterviewType = type }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Schedule_ApplicationIdBang0_BaoLoi()
    {
        var result = _scheduleValidator.Validate(ValidSchedule() with { ApplicationId = 0 });

        result.Errors.Should().ContainSingle(e => e.PropertyName == nameof(ScheduleInterviewCommand.ApplicationId));
    }

    [Fact]
    public void Schedule_ThoiGianBatDauTrongQuaKhu_BaoLoiBR01()
    {
        var past = DateTime.UtcNow.AddHours(-1);

        var result = _scheduleValidator.Validate(ValidSchedule() with { StartTime = past, EndTime = past.AddHours(1) });

        result.Errors.Should().ContainSingle(e => e.PropertyName == nameof(ScheduleInterviewCommand.StartTime))
            .Which.ErrorMessage.Should().Contain("BR-01");
    }

    [Fact]
    public void Schedule_GioKetThucTruocGioBatDau_BaoLoi()
    {
        var command = ValidSchedule();

        var result = _scheduleValidator.Validate(command with { EndTime = command.StartTime.AddMinutes(-1) });

        result.Errors.Should().ContainSingle(e => e.PropertyName == nameof(ScheduleInterviewCommand.EndTime));
    }

    [Theory]
    [InlineData("")]
    [InlineData("online")]   // phân biệt hoa thường theo API contract
    [InlineData("VIDEO")]
    public void Schedule_HinhThucKhongHopLe_BaoLoi(string type)
    {
        var result = _scheduleValidator.Validate(ValidSchedule() with { InterviewType = type });

        result.Errors.Should().Contain(e => e.PropertyName == nameof(ScheduleInterviewCommand.InterviewType));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Schedule_ThieuDiaDiem_BaoLoi(string? location)
    {
        var result = _scheduleValidator.Validate(ValidSchedule() with { LocationOrLink = location! });

        result.Errors.Should().Contain(e => e.PropertyName == nameof(ScheduleInterviewCommand.LocationOrLink));
    }

    [Fact]
    public void Schedule_DiaDiemQua255KyTu_BaoLoi()
    {
        var result = _scheduleValidator.Validate(ValidSchedule() with { LocationOrLink = new string('a', 256) });

        result.Errors.Should().ContainSingle(e => e.PropertyName == nameof(ScheduleInterviewCommand.LocationOrLink))
            .Which.ErrorMessage.Should().Contain("255");
    }

    [Fact]
    public void Respond_ChapNhanKhongCanLyDo_HopLe()
    {
        _respondValidator.Validate(new RespondInterviewCommand(70, true, null)).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Respond_TuChoiKhongCoLyDo_BaoLoi(string? reason)
    {
        var result = _respondValidator.Validate(new RespondInterviewCommand(70, false, reason));

        result.Errors.Should().ContainSingle(e => e.PropertyName == nameof(RespondInterviewCommand.Reason));
    }

    // INT-UT-075
    [Fact]
    public void Schedule_GioKetThucBangGioBatDau_BaoLoi()
    {
        var valid = ValidSchedule();
        var result = _scheduleValidator.Validate(valid with { EndTime = valid.StartTime });

        result.Errors.Should().ContainSingle(e => e.PropertyName == nameof(ScheduleInterviewCommand.EndTime));
    }

    // INT-UT-079
    [Fact]
    public void Schedule_DiaDiemDung255KyTu_HopLe()
    {
        _scheduleValidator.Validate(ValidSchedule() with { LocationOrLink = new string('a', 255) }).IsValid.Should().BeTrue();
    }

    // INT-UT-083
    [Fact]
    public void Respond_TuChoiCoLyDo_HopLe()
    {
        _respondValidator.Validate(new RespondInterviewCommand(70, false, "Trùng lịch")).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Respond_IdKhongHopLe_BaoLoi()
    {
        var result = _respondValidator.Validate(new RespondInterviewCommand(0, true, null));

        result.Errors.Should().ContainSingle(e => e.PropertyName == nameof(RespondInterviewCommand.Id));
    }
}
