using FluentAssertions;
using HR.Application.SavedJobs.Commands.ToggleSaveJob;
using Xunit;

namespace HR.UnitTests.SavedJobs.Commands.ToggleSaveJob;

public class ToggleSaveJobValidatorTests
{
    private readonly ToggleSaveJobValidator _validator = new();

    // SAVE-UT-009
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Validate_JobIdKhongDuong_CoLoi(int jobId)
    {
        var result = _validator.Validate(new ToggleSaveJobCommand(jobId));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(e => e.PropertyName == "JobId" && e.ErrorMessage == "ID tin tuyển dụng không hợp lệ.");
    }

    // SAVE-UT-010
    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public void Validate_JobIdDuong_HopLe(int jobId) =>
        _validator.Validate(new ToggleSaveJobCommand(jobId)).IsValid.Should().BeTrue();
}
