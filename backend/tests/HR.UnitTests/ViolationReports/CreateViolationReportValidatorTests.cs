using FluentValidation.TestHelper;
using HR.Application.ViolationReports.Commands.CreateViolationReport;
using HR.Application.ViolationReports.Dtos;
using HR.Domain.Enums;
using Xunit;

namespace HR.UnitTests.ViolationReports;

public class CreateViolationReportValidatorTests
{
    private readonly CreateViolationReportValidator _validator = new();

    [Fact]
    public void Should_Have_Error_When_Reason_Is_Empty()
    {
        var request = new CreateViolationReportRequest
        {
            TargetId = 1,
            TargetType = ViolationTargetType.JOB,
            Reason = ""
        };
        var command = new CreateViolationReportCommand(request);
        var result = _validator.TestValidate(command);
        result.ShouldHaveValidationErrorFor(x => x.Request.Reason);
    }

    [Fact]
    public void Should_Have_Error_When_TargetId_Is_Zero()
    {
        var request = new CreateViolationReportRequest
        {
            TargetId = 0,
            TargetType = ViolationTargetType.JOB,
            Reason = "Tin đăng lừa đảo"
        };
        var command = new CreateViolationReportCommand(request);
        var result = _validator.TestValidate(command);
        result.ShouldHaveValidationErrorFor(x => x.Request.TargetId);
    }

    [Fact]
    public void Should_Pass_When_Request_Is_Valid()
    {
        var request = new CreateViolationReportRequest
        {
            TargetId = 10,
            TargetType = ViolationTargetType.COMPANY,
            Reason = "Thông tin công ty mạo danh",
            Description = "Công ty này không đúng địa chỉ đăng ký kinh doanh."
        };
        var command = new CreateViolationReportCommand(request);
        var result = _validator.TestValidate(command);
        result.ShouldNotHaveAnyValidationErrors();
    }

    private static CreateViolationReportCommand Cmd(int targetId = 10, string reason = "Lừa đảo", string? description = null) =>
        new(new CreateViolationReportRequest { TargetId = targetId, TargetType = ViolationTargetType.JOB, Reason = reason, Description = description });

    [Fact]
    public void Validate_RequestNull_CoLoi()
    {
        var result = _validator.TestValidate(new CreateViolationReportCommand(null!));

        result.ShouldHaveValidationErrorFor(x => x.Request)
            .WithErrorMessage("Yêu cầu báo cáo vi phạm không được để trống.");
    }

    [Theory]
    [InlineData(255, true)]
    [InlineData(256, false)]
    public void Validate_DoDaiLyDo_BienTren(int length, bool valid)
    {
        var result = _validator.TestValidate(Cmd(reason: new string('a', length)));

        if (valid) result.ShouldNotHaveValidationErrorFor(x => x.Request.Reason);
        else result.ShouldHaveValidationErrorFor(x => x.Request.Reason)
            .WithErrorMessage("Lý do báo cáo vi phạm không được vượt quá 255 ký tự.");
    }

    [Theory]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    [InlineData(-1, true)]   // -1 = Description null
    public void Validate_DoDaiMoTa_BienTren(int length, bool valid)
    {
        var result = _validator.TestValidate(Cmd(description: length < 0 ? null : new string('a', length)));

        if (valid) result.ShouldNotHaveValidationErrorFor(x => x.Request.Description);
        else result.ShouldHaveValidationErrorFor(x => x.Request.Description)
            .WithErrorMessage("Mô tả vi phạm không được vượt quá 1000 ký tự.");
    }

    [Fact]
    public void Validate_TargetIdAm_CoLoi()
    {
        _validator.TestValidate(Cmd(targetId: -1)).ShouldHaveValidationErrorFor(x => x.Request.TargetId);
    }
}
