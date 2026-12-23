using FluentAssertions;
using HR.Application.Companies.Commands.UpdateCompany;
using Xunit;

namespace HR.UnitTests.Companies.Commands.UpdateCompany;

public class UpdateCompanyValidatorTests
{
    private readonly UpdateCompanyValidator _validator;

    public UpdateCompanyValidatorTests()
    {
        _validator = new UpdateCompanyValidator();
    }

    [Fact]
    public void Validate_WhenLogoSizeExceeds2MB_ShouldHaveError()
    {
        // Arrange
        var command = new UpdateCompanyCommand(
            Id: 1,
            Name: "Company Test",
            LogoUrl: "https://example.com/large_file_logo.png", // simulated >2MB file URL
            BannerUrl: "https://example.com/banner.png",
            Description: "A valid company description text.",
            Website: "https://companytest.com",
            SizeRange: "10-50",
            Industry: "IT",
            AddressList: "Test address"
        );

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "LogoUrl" && e.ErrorMessage == "CV_FILE_TOO_LARGE");
    }

    [Fact]
    public void Validate_WhenBannerNotImage_ShouldHaveError()
    {
        // Arrange
        var command = new UpdateCompanyCommand(
            Id: 1,
            Name: "Company Test",
            LogoUrl: "https://example.com/logo.png",
            BannerUrl: "https://example.com/banner_file.zip", // simulated invalid zip extension
            Description: "A valid company description text.",
            Website: "https://companytest.com",
            SizeRange: "10-50",
            Industry: "IT",
            AddressList: "Test address"
        );

        // Act
        var result = _validator.Validate(command);

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "BannerUrl" && e.ErrorMessage == "Định dạng ảnh bìa không hợp lệ.");
    }

    private static UpdateCompanyCommand Valid() => new(
        Id: 1, Name: "Công ty Hợp Lệ", LogoUrl: null, BannerUrl: null, Description: "Mô tả", Website: null,
        SizeRange: "10-50", Industry: "IT", AddressList: "Hà Nội");

    // COMP-UT-012
    [Fact]
    public void Validate_DuLieuHopLe_KhongCoLoi()
    {
        _validator.Validate(Valid()).IsValid.Should().BeTrue();
    }

    // COMP-UT-013
    public static TheoryData<string> InvalidNames => new() { "", " ", new string('a', 151) };

    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void Validate_TenRongHoacQuaDai_BaoLoi(string name)
    {
        var result = _validator.Validate(Valid() with { Name = name });

        result.Errors.Should().Contain(e => e.PropertyName == "Name");
    }

    // COMP-UT-014
    [Fact]
    public void Validate_TenDung150KyTu_HopLe()
    {
        _validator.Validate(Valid() with { Name = new string('a', 150) }).Errors.Should().NotContain(e => e.PropertyName == "Name");
    }

    // COMP-UT-015
    [Theory]
    [InlineData("abc")]
    [InlineData("/relative/path")]   // [BUG-COMP-03] Linux: file:///relative/path
    [InlineData("ftp://a.vn")]
    [InlineData("javascript:alert(1)")]
    public void Validate_WebsiteKhongPhaiUrlTuyetDoi_BaoLoi(string website)
    {
        _validator.Validate(Valid() with { Website = website }).Errors.Should().Contain(e => e.PropertyName == "Website");
    }

    // COMP-UT-016
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://a.vn")]
    [InlineData("http://a.vn/gioi-thieu")]
    public void Validate_WebsiteRongHoacUrlHopLe_KhongBaoLoi(string? website)
    {
        _validator.Validate(Valid() with { Website = website }).Errors.Should().NotContain(e => e.PropertyName == "Website");
    }

    // COMP-UT-017
    [Theory]
    [InlineData("SizeRange")]
    [InlineData("Industry")]
    [InlineData("AddressList")]
    public void Validate_ThieuQuyMoNganhHoacDiaChi_BaoLoi(string field)
    {
        var command = field switch
        {
            "SizeRange" => Valid() with { SizeRange = "" },
            "Industry" => Valid() with { Industry = "" },
            _ => Valid() with { AddressList = "" },
        };

        var errors = _validator.Validate(command).Errors;

        errors.Should().ContainSingle().Which.PropertyName.Should().Be(field);
    }
}
