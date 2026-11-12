using HR.Domain.Enums;

namespace HR.Domain.Rules;

/// <summary>Hạn mức của một gói dịch vụ.</summary>
/// <param name="MaxJobs">Số tin tuyển dụng đang mở cùng lúc (đã đăng / chờ duyệt / tạm dừng).</param>
/// <param name="MaxCvViews">Số hồ sơ ứng viên được mở khóa thông tin liên hệ + CV mỗi tháng.</param>
/// <param name="MaxRecruiters">Số tài khoản nhà tuyển dụng của doanh nghiệp.</param>
/// <param name="AiScreening">Được dùng AI sàng lọc / xếp hạng ứng viên.</param>
public sealed record PlanLimits(
    SubscriptionPlan Plan,
    decimal MonthlyPriceVnd,
    int MaxJobs,
    int MaxCvViews,
    int MaxRecruiters,
    bool AiScreening);

/// <summary>
/// Nguồn DUY NHẤT cho giá và hạn mức các gói (trước đây chép tay ở webhook, checkout, danh sách gói,
/// gói hiện tại và background worker — dễ lệch nhau).
/// </summary>
public static class SubscriptionPlanCatalog
{
    private static readonly Dictionary<SubscriptionPlan, PlanLimits> Plans = new()
    {
        [SubscriptionPlan.FREE] = new(SubscriptionPlan.FREE, 0, MaxJobs: 3, MaxCvViews: 10, MaxRecruiters: 1, AiScreening: false),
        [SubscriptionPlan.PRO] = new(SubscriptionPlan.PRO, 1_990_000, MaxJobs: 15, MaxCvViews: 100, MaxRecruiters: 5, AiScreening: true),
        [SubscriptionPlan.BUSINESS] = new(SubscriptionPlan.BUSINESS, 4_990_000, MaxJobs: 50, MaxCvViews: 500, MaxRecruiters: 15, AiScreening: true),
        [SubscriptionPlan.ENTERPRISE] = new(SubscriptionPlan.ENTERPRISE, 9_990_000, MaxJobs: 9999, MaxCvViews: 2500, MaxRecruiters: 50, AiScreening: true),
    };

    public static PlanLimits Get(SubscriptionPlan plan) => Plans.TryGetValue(plan, out var limits) ? limits : Plans[SubscriptionPlan.FREE];

    public static PlanLimits Free => Plans[SubscriptionPlan.FREE];

    /// <summary>Giảm giá khi thanh toán trọn năm (12 tháng trở lên).</summary>
    public const decimal YearlyDiscountRate = 0.20m;

    /// <summary>Tổng tiền cho số tháng (từ 12 tháng được giảm 20%). Checkout và webhook dùng chung để khớp số tiền.</summary>
    public static decimal TotalPrice(SubscriptionPlan plan, int months)
    {
        var total = Get(plan).MonthlyPriceVnd * months;
        return months >= 12 ? Math.Round(total * (1 - YearlyDiscountRate), 0) : total;
    }

    /// <summary>Số tháng (1..24) tương ứng đúng số tiền đã thanh toán; null nếu số tiền không khớp gói.</summary>
    public static int? MonthsForAmount(SubscriptionPlan plan, decimal amount)
    {
        if (Get(plan).MonthlyPriceVnd <= 0) return null;
        for (var m = 1; m <= 24; m++)
        {
            if (TotalPrice(plan, m) == amount) return m;
        }
        return null;
    }
}
