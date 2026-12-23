using FluentAssertions;
using HR.Application.Applications.Commands.ChangeApplicationStatus;
using HR.Application.Applications.Commands.SubmitApplication;
using Xunit;

namespace HR.UnitTests.Applications;

/// <summary>Kiểm thử validator nộp đơn và đổi trạng thái đơn ứng tuyển.</summary>
public class ApplicationValidatorsTests
{
    private readonly SubmitApplicationValidator _submit = new();
    private readonly ChangeApplicationStatusValidator _change = new();

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void SubmitValidator_JobIdKhongDuong_CoLoi(int jobId)
    {
        var result = _submit.Validate(new SubmitApplicationCommand(jobId, 1, null));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "JobId")
            .Which.ErrorMessage.Should().Be("ID tin tuyển dụng không hợp lệ.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void SubmitValidator_CandidateCvIdKhongDuong_CoLoi(int cvId)
    {
        var result = _submit.Validate(new SubmitApplicationCommand(1, cvId, null));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "CandidateCvId");
    }

    [Theory]
    [InlineData(3000, true)]
    [InlineData(3001, false)]
    public void SubmitValidator_DoDaiThuXinViec_ToiDa3000(int length, bool expectedValid)
    {
        var result = _submit.Validate(new SubmitApplicationCommand(1, 1, new string('a', length)));

        result.IsValid.Should().Be(expectedValid);
        if (!expectedValid) result.Errors.Should().ContainSingle(e => e.PropertyName == "CoverLetter");
    }

    [Fact]
    public void SubmitValidator_HopLeThuXinViecNull_KhongLoi()
    {
        _submit.Validate(new SubmitApplicationCommand(1, 1, null)).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void ChangeStatusValidator_IdKhongDuong_CoLoi(int id)
    {
        var result = _change.Validate(new ChangeApplicationStatusCommand(id, "SCREENING"));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "Id");
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("FOO")]
    [InlineData("99")]
    [InlineData("SUBMITTED")]
    public void ChangeStatusValidator_TrangThaiRongHoacKhongHopLe_CoLoi(string? status)
    {
        var result = _change.Validate(new ChangeApplicationStatusCommand(1, status!));

        result.Errors.Should().Contain(e => e.PropertyName == "Status" && e.ErrorMessage == "Trạng thái ứng tuyển không hợp lệ.");
    }

    [Theory]
    [InlineData("screening")]
    [InlineData("HIRED")]
    [InlineData("Withdrawn")]
    public void ChangeStatusValidator_TrangThaiHopLeKhongPhanBietHoaThuong_KhongLoi(string status)
    {
        _change.Validate(new ChangeApplicationStatusCommand(1, status)).IsValid.Should().BeTrue();
    }
}
