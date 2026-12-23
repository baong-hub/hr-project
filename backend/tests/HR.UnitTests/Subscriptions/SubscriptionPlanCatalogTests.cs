using FluentAssertions;
using HR.Domain.Enums;
using HR.Domain.Rules;
using Xunit;

namespace HR.UnitTests.Subscriptions;

/// <summary>Danh mục gói: giá, hạn mức, tổng tiền theo số tháng và suy ngược số tháng từ số tiền (SUB-UT-001..005).</summary>
public class SubscriptionPlanCatalogTests
{
    // SUB-UT-001
    [Theory]
    [InlineData(SubscriptionPlan.FREE, 0, 3, 10, 1, false)]
    [InlineData(SubscriptionPlan.PRO, 1_990_000, 15, 100, 5, true)]
    [InlineData(SubscriptionPlan.BUSINESS, 4_990_000, 50, 500, 15, true)]
    [InlineData(SubscriptionPlan.ENTERPRISE, 9_990_000, 9999, 2500, 50, true)]
    public void Get_MoiGoi_TraDungGiaVaHanMuc(SubscriptionPlan plan, long price, int maxJobs, int maxCvViews, int maxRecruiters, bool ai)
    {
        var limits = SubscriptionPlanCatalog.Get(plan);

        limits.Plan.Should().Be(plan);
        limits.MonthlyPriceVnd.Should().Be(price);
        limits.MaxJobs.Should().Be(maxJobs);
        limits.MaxCvViews.Should().Be(maxCvViews);
        limits.MaxRecruiters.Should().Be(maxRecruiters);
        limits.AiScreening.Should().Be(ai);
    }

    // SUB-UT-002
    [Fact]
    public void Get_GoiNgoaiDanhMuc_TraHanMucFree()
    {
        SubscriptionPlanCatalog.Get((SubscriptionPlan)99).Should().Be(SubscriptionPlanCatalog.Free);
    }

    // SUB-UT-003
    [Theory]
    [InlineData(1, 1_990_000)]
    [InlineData(11, 21_890_000)]
    [InlineData(12, 19_104_000)]
    [InlineData(24, 38_208_000)]
    public void TotalPrice_TheoSoThang_GiamGia20TuThang12(int months, long expected)
    {
        SubscriptionPlanCatalog.TotalPrice(SubscriptionPlan.PRO, months).Should().Be(expected);
    }

    // SUB-UT-004
    [Theory]
    [InlineData(1_990_000, 1)]
    [InlineData(19_104_000, 12)]
    [InlineData(38_208_000, 24)]
    public void MonthsForAmount_SoTienKhopGia_TraSoThang(long amount, int expectedMonths)
    {
        SubscriptionPlanCatalog.MonthsForAmount(SubscriptionPlan.PRO, amount).Should().Be(expectedMonths);
    }

    // SUB-UT-005
    [Theory]
    [InlineData(SubscriptionPlan.FREE, 0)]
    [InlineData(SubscriptionPlan.FREE, 1_990_000)]
    [InlineData(SubscriptionPlan.PRO, 1_990_001)]
    [InlineData(SubscriptionPlan.PRO, 39_800_000)] // = TotalPrice(PRO, 25): quá 24 tháng
    public void MonthsForAmount_GoiFreeHoacSoTienLechHoacQua24Thang_TraNull(SubscriptionPlan plan, long amount)
    {
        SubscriptionPlanCatalog.TotalPrice(SubscriptionPlan.PRO, 25).Should().Be(39_800_000);

        SubscriptionPlanCatalog.MonthsForAmount(plan, amount).Should().BeNull();
    }
}
