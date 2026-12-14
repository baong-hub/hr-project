using FluentAssertions;
using HR.Infrastructure.Persistence;
using Xunit;

namespace HR.UnitTests.UserSettings;

/// <summary>
/// Cấu hình hệ thống từng bị lưu sai bảng mã: giá trị bị mã hoá UTF-8 hai lần ("CÃ´ng ty") phải được khôi phục,
/// chuỗi tiếng Việt bình thường giữ nguyên.
/// </summary>
public class SettingConfigSeedTests
{
    [Theory]
    [InlineData("CÃ´ng ty TNHH HaMo Group - PhÃ²ng Tuyá»ƒn Dá»¥ng", "Công ty TNHH HaMo Group - Phòng Tuyển Dụng")]
    [InlineData("MÃ¡y chá»§ SMTP gá»­i mail", "Máy chủ SMTP gửi mail")]
    public void TryRepairMojibake_ChuoiBiMaHoaHaiLan_KhoiPhucDungTiengViet(string broken, string expected)
    {
        DataSeeder.TryRepairMojibake(broken, out var repaired).Should().BeTrue();
        repaired.Should().Be(expected);
    }

    [Theory]
    [InlineData("Công ty TNHH HaMo Group - Phòng Tuyển Dụng")]
    [InlineData("NGÃ BA HUẾ")]
    [InlineData("baong@seryn.vn")]
    [InlineData("")]
    [InlineData(null)]
    public void TryRepairMojibake_ChuoiBinhThuong_GiuNguyen(string? value)
    {
        DataSeeder.TryRepairMojibake(value, out _).Should().BeFalse();
    }
}
