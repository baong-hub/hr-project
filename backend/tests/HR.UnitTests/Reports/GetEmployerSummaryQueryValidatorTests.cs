using FluentAssertions;
using HR.Application.Reports.Queries.GetEmployerSummary;
using Xunit;

namespace HR.UnitTests.Reports;

public class GetEmployerSummaryQueryValidatorTests
{
    private readonly GetEmployerSummaryQueryValidator _validator = new();

    // RPT-UT-012
    [Fact]
    public void Validate_TuNgaySaiDinhDang_CoLoiTruongFrom()
    {
        var result = _validator.Validate(new GetEmployerSummaryQuery("2026-13-45", null));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "From")
            .Which.ErrorMessage.Should().Be("Ngày bắt đầu không đúng định dạng YYYY-MM-DD");
    }

    // RPT-UT-013
    [Fact]
    public void Validate_DenNgaySaiDinhDang_CoLoiTruongTo()
    {
        var result = _validator.Validate(new GetEmployerSummaryQuery(null, "abc"));

        result.Errors.Should().ContainSingle(e => e.PropertyName == "To")
            .Which.ErrorMessage.Should().Be("Ngày kết thúc không đúng định dạng YYYY-MM-DD");
    }

    // RPT-UT-014
    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    public void Validate_KhongTruyenNgay_HopLe(string? from, string? to)
    {
        _validator.Validate(new GetEmployerSummaryQuery(from, to)).IsValid.Should().BeTrue();
    }

    // RPT-UT-015
    [Fact]
    public void Validate_NgayHopLe_KhongCoLoi()
    {
        _validator.Validate(new GetEmployerSummaryQuery("2026-12-01", "2026-12-31")).Errors.Should().BeEmpty();
    }
}
