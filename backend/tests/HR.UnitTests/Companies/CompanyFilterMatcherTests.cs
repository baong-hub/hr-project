using FluentAssertions;
using HR.Application.Companies.Queries.GetCompanies;
using Xunit;

namespace HR.UnitTests.Companies;

/// <summary>Chuẩn hoá và so khớp bộ lọc ngành / tỉnh của danh sách công ty (COMP-UT-047..052).</summary>
public class CompanyFilterMatcherTests
{
    // COMP-UT-047
    [Theory]
    [InlineData("cong-nghe-thong-tin", "cong-nghe-thong-tin")]
    [InlineData("Kế toán / Kiểm toán", "ke-toan-kiem-toan")]
    [InlineData("IT", "cong-nghe-thong-tin")]
    [InlineData("khac", "khac")]
    [InlineData("other", "khac")]
    [InlineData("   ", null)]
    [InlineData("xyz", null)]
    public void ResolveCategoryCode_MaTenHoacMaCu_TraMaChuan(string input, string? expected)
    {
        CompanyFilterMatcher.ResolveCategoryCode(input).Should().Be(expected);
    }

    // COMP-UT-048
    [Theory]
    [InlineData("HCM", "ho-chi-minh")]
    [InlineData("TP. Hồ Chí Minh", "ho-chi-minh")]
    [InlineData("ha-noi", "ha-noi")]
    [InlineData(null, null)]
    public void ResolveProvinceCode_MaCuTenHoacAlias_TraMaChuan(string? input, string? expected)
    {
        CompanyFilterMatcher.ResolveProvinceCode(input).Should().Be(expected);
    }

    // COMP-UT-049
    [Fact]
    public void MatchesCategory_CumTuNamTrongCumDaiHon_KhongTinh()
    {
        CompanyFilterMatcher.MatchesCategory("dien-dien-tu-vien-thong", "Thương mại điện tử", null).Should().BeFalse();
        CompanyFilterMatcher.MatchesCategory("ban-le-tieu-dung-tmdt", "Thương mại điện tử", null).Should().BeTrue();
    }

    // COMP-UT-050
    [Fact]
    public void MatchesCategory_MaKhac_ChiKhopCongTyKhongThuocNganhNao()
    {
        CompanyFilterMatcher.MatchesCategory("khac", "Nuôi trồng thuỷ sản đặc biệt", null).Should().BeTrue();
        CompanyFilterMatcher.MatchesCategory("khac", "Công nghệ thông tin", "IT").Should().BeFalse();
    }

    // COMP-UT-051
    [Fact]
    public void CategoriesOf_IndustryCodeCuChiDungKhiTenKhongNhanDien()
    {
        CompanyFilterMatcher.CategoriesOf("", "FINANCE").Should().BeEquivalentTo(new[] { "ngan-hang-tai-chinh" });
        CompanyFilterMatcher.CategoriesOf("Bảo hiểm", "FINANCE").Should().BeEquivalentTo(new[] { "bao-hiem" });
    }

    // COMP-UT-052
    [Theory]
    [InlineData("ho-chi-minh", "ho-chi-minh", null, true)]
    [InlineData("ho-chi-minh", "HCM", null, true)]
    [InlineData("ho-chi-minh", null, "Quận 7, TP. HCM", true)]
    [InlineData("ha-noi", null, "Hà Nam", false)]
    public void MatchesProvince_ProvinceCodeLuuSanHoacDiaChi_Khop(string filter, string? stored, string? address, bool expected)
    {
        CompanyFilterMatcher.MatchesProvince(filter, stored, address).Should().Be(expected);
    }
}
