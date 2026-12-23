using System;
using System.Linq;
using FluentAssertions;
using HR.Application.Jobs.Commands.CreateJob;
using Xunit;

namespace HR.UnitTests.Jobs.Commands.CreateJob;

public class CreateJobValidatorTests
{
    private readonly CreateJobValidator _validator;

    public CreateJobValidatorTests()
    {
        _validator = new CreateJobValidator();
    }

    // JOB-UT-020 [BUG-JOB-03]
    [Fact]
    public void Validate_LuongTuAmKhongCoLuongDen_CoLoi()
    {
        var command = new CreateJobCommand(
            Title: "QA Engineer",
            Description: "Standard description with at least fifty characters requirement.",
            Requirements: "Standard requirements with at least fifty characters requirement.",
            Benefits: "Gym membership",
            SalaryFrom: -5,
            SalaryTo: null,
            City: "Hà Nội",
            ExpiredAt: DateTime.Today.AddDays(30));

        var result = _validator.Validate(command);

        result.Errors.Should().ContainSingle(e => e.PropertyName == "SalaryFrom" && e.ErrorMessage == "Lương tối thiểu phải >= 0.");
    }

    [Fact]
    public void Validate_WhenSalaryMinGreaterThanMax_ShouldHaveError()
    {
        // Arrange
        var command = new CreateJobCommand(
            Title: "QA Engineer",
            Description: "Standard description with at least fifty characters requirement.",
            Requirements: "Standard requirements with at least fifty characters requirement.",
            Benefits: "Gym membership",
            SalaryFrom: 25000000,
            SalaryTo: 20000000, // min > max [BR-01]
            City: "Hà Nội",
            ExpiredAt: DateTime.Today.AddDays(30)
        );

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "SalaryFrom" && e.ErrorMessage == "Lương tối thiểu không được lớn hơn lương tối đa.");
    }

    [Fact]
    public void Validate_WhenExpiredAtTooShort_ShouldHaveError()
    {
        // Arrange
        var command = new CreateJobCommand(
            Title: "Standard Java Dev",
            Description: "Standard description with at least fifty characters requirement.",
            Requirements: "Standard requirements with at least fifty characters requirement.",
            Benefits: "Gym membership",
            SalaryFrom: 15000000,
            SalaryTo: 20000000,
            City: "Hà Nội",
            ExpiredAt: DateTime.Today.AddDays(5) // Too short, < 7 days [BR-02]
        );

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "ExpiredAt" && e.ErrorMessage.Contains("Hạn ứng tuyển phải nằm trong khoảng từ 7 đến 90 ngày"));
    }

    [Fact]
    public void Validate_WhenExpiredAtTooLong_ShouldHaveError()
    {
        // Arrange
        var command = new CreateJobCommand(
            Title: "Standard Python Dev",
            Description: "Standard description with at least fifty characters requirement.",
            Requirements: "Standard requirements with at least fifty characters requirement.",
            Benefits: "Gym membership",
            SalaryFrom: 15000000,
            SalaryTo: 20000000,
            City: "Hà Nội",
            ExpiredAt: DateTime.Today.AddDays(95) // Too long, > 90 days [BR-02]
        );

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "ExpiredAt" && e.ErrorMessage.Contains("Hạn ứng tuyển phải nằm trong khoảng từ 7 đến 90 ngày"));
    }

    [Fact]
    public void Validate_WhenTitleEmpty_ShouldHaveError()
    {
        // Arrange
        var command = new CreateJobCommand(
            Title: "", // Empty Title
            Description: "Standard description with at least fifty characters requirement.",
            Requirements: "Standard requirements with at least fifty characters requirement.",
            Benefits: "Gym membership",
            SalaryFrom: 15000000,
            SalaryTo: 20000000,
            City: "Hà Nội",
            ExpiredAt: DateTime.Today.AddDays(30)
        );

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "Title" && e.ErrorMessage == "Tiêu đề không được để trống.");
    }

    private static CreateJobCommand Valid() => new(
        Title: "QA Engineer",
        Description: "Mô tả công việc",
        Requirements: "Yêu cầu công việc",
        Benefits: null,
        SalaryFrom: 10_000_000,
        SalaryTo: 20_000_000,
        City: "Hà Nội",
        ExpiredAt: DateTime.Today.AddDays(30));

    // JOB-UT-017
    [Theory]
    [InlineData(7)]
    [InlineData(90)]
    public void Validate_HanNopBien7Va90Ngay_HopLe(int days)
    {
        var result = _validator.Validate(Valid() with { ExpiredAt = DateTime.Today.AddDays(days) });

        result.Errors.Should().NotContain(e => e.PropertyName == "ExpiredAt");
    }

    // JOB-UT-018
    [Fact]
    public void Validate_TruongBatBuocTrong_CoLoiTungTruong()
    {
        var result = _validator.Validate(Valid() with { Description = "", Requirements = "", City = "" });

        result.Errors.Select(e => e.PropertyName).Distinct().Should().BeEquivalentTo("Description", "Requirements", "City");
        result.Errors.Should().Contain(e => e.PropertyName == "Description" && e.ErrorMessage == "Mô tả công việc không được để trống.");
        result.Errors.Should().Contain(e => e.PropertyName == "Requirements" && e.ErrorMessage == "Yêu cầu công việc không được để trống.");
        result.Errors.Should().Contain(e => e.PropertyName == "City" && e.ErrorMessage == "Thành phố không được để trống.");
    }

    // JOB-UT-019
    [Theory]
    [InlineData(150, 50, true)]
    [InlineData(151, 50, false)]
    [InlineData(150, 51, false)]
    public void Validate_DoDaiTieuDeVaThanhPho_KiemTraBien(int titleLength, int cityLength, bool valid)
    {
        var result = _validator.Validate(Valid() with { Title = new string('T', titleLength), City = new string('C', cityLength) });

        result.IsValid.Should().Be(valid);
        if (titleLength > 150)
            result.Errors.Should().ContainSingle(e => e.PropertyName == "Title" && e.ErrorMessage == "Tiêu đề không quá 150 ký tự.");
        if (cityLength > 50)
            result.Errors.Should().ContainSingle(e => e.PropertyName == "City" && e.ErrorMessage == "Thành phố không quá 50 ký tự.");
    }

    // JOB-UT-021
    [Fact]
    public void Validate_LuongDenAm_CoLoi()
    {
        var result = _validator.Validate(Valid() with { SalaryFrom = null, SalaryTo = -1 });

        result.Errors.Should().ContainSingle(e => e.PropertyName == "SalaryTo" && e.ErrorMessage == "Lương tối đa phải >= 0.");
    }

    // JOB-UT-022
    [Fact]
    public void Validate_KhongCongBoLuong_HopLe()
    {
        var result = _validator.Validate(Valid() with { SalaryFrom = null, SalaryTo = null });

        result.IsValid.Should().BeTrue();
    }
}
