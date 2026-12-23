using System.Linq;
using FluentAssertions;
using HR.Domain.Reference;
using Xunit;

namespace HR.UnitTests.MasterData;

/// <summary>
/// AdministrativeReference — các ca bổ sung của module MasterData (MD-UT-009..017). Đặt riêng file này (không thêm vào
/// HR.UnitTests/Jobs/AdministrativeReferenceTests.cs) để không đụng file của module Jobs.
/// </summary>
public class AdministrativeReferenceMasterDataTests
{
    // MD-UT-009
    [Theory]
    [InlineData("ha-noi", "ha-noi")]
    [InlineData("HA-NOI", "ha-noi")]
    [InlineData("HN", "ha-noi")]
    [InlineData("hcm", "ho-chi-minh")]
    public void MatchProvince_MaChuanVaMaCu_TraMaChuan(string input, string expected) =>
        AdministrativeReference.MatchProvince(input).Should().Be(expected);

    // MD-UT-010
    [Theory]
    [InlineData("Quận 1, TP. Hồ Chí Minh", "ho-chi-minh")]
    [InlineData("Khu công nghiệp VSIP Bình Dương", "ho-chi-minh")]
    [InlineData("Số 5 Cầu Giấy, Hà Nội", "ha-noi")]
    public void MatchProvince_ChuoiDiaChi_KhopTheoChuoiCon(string input, string expected) =>
        AdministrativeReference.MatchProvince(input).Should().Be(expected);

    // MD-UT-011
    [Theory]
    [InlineData("cong-nghe-thong-tin", "cong-nghe-thong-tin")]
    [InlineData("SALES", "kinh-doanh-ban-hang")]
    [InlineData("Hospitality", "nha-hang-khach-san")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    public void MatchCategory_MaChuanMaCuVaRong(string? input, string? expected) =>
        AdministrativeReference.MatchCategory(input).Should().Be(expected);

    // MD-UT-012
    [Theory]
    [InlineData("Lập trình viên .NET", "cong-nghe-thong-tin")]
    [InlineData("Kế toán tổng hợp", "ke-toan-kiem-toan")]
    [InlineData("Bác sĩ đa khoa", "y-te-duoc")]
    [InlineData("Nhân viên kho vận", "van-tai-kho-van-logistics")]
    public void MatchCategory_TuKhoaKhopNguyenTu_KhongKhopNham(string input, string expected) =>
        AdministrativeReference.MatchCategory(input).Should().Be(expected);

    // MD-UT-012 (vế "Edit video": "it" nằm trong từ, không được khớp CNTT)
    [Fact]
    public void MatchCategory_TuKhoaKhopNguyenTu_KhongKhopNham_EditVideo() =>
        AdministrativeReference.MatchCategory("Edit video").Should().NotBe("cong-nghe-thong-tin");

    // MD-UT-013
    [Fact]
    public void MatchCategory_ChuoiVoNghia_TraNull() =>
        AdministrativeReference.MatchCategory("zzqq xxww").Should().BeNull();

    // MD-UT-014
    [Theory]
    [InlineData("HN", "ha-noi")]
    [InlineData("HA-NOI", "ha-noi")]
    [InlineData("abc", "abc")]
    public void CanonicalProvinceCode_MaCuMaChuanVaMaLa(string input, string expected) =>
        AdministrativeReference.CanonicalProvinceCode(input).Should().Be(expected);

    // MD-UT-015
    [Theory]
    [InlineData("IT", "cong-nghe-thong-tin")]
    [InlineData("Cong-Nghe-Thong-Tin", "cong-nghe-thong-tin")]
    [InlineData("abc", "abc")]
    public void CanonicalCategoryCode_MaCuMaChuanVaMaLa(string input, string expected) =>
        AdministrativeReference.CanonicalCategoryCode(input).Should().Be(expected);

    // MD-UT-016
    [Theory]
    [InlineData("province", "ha-noi", new[] { "HN" })]
    [InlineData("category", "cong-nghe-thong-tin", new[] { "IT", "SOFTWARE" })]
    [InlineData("province", "lam-dong", new string[0])]
    [InlineData("category", "khong-co-ma-cu", new string[0])]
    public void LegacyCodesOf_TraVeMaCuTuongUng(string kind, string code, string[] expected)
    {
        var actual = kind == "province"
            ? AdministrativeReference.LegacyProvinceCodesOf(code)
            : AdministrativeReference.LegacyCategoryCodesOf(code);

        actual.Should().BeEquivalentTo(expected);
    }

    // MD-UT-017
    [Theory]
    [InlineData("  Hà   Nội! ", "ha noi")]
    [InlineData("Đà-Nẵng", "da nang")]
    [InlineData("TP.HCM", "tp hcm")]
    [InlineData(null, "")]
    public void Normalize_BoDauKyTuDacBietVaKhoangTrang(string? input, string expected) =>
        AdministrativeReference.Normalize(input).Should().Be(expected);
}
