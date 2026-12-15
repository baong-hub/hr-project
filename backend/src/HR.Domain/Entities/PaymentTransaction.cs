using System;
using HR.Domain.Enums;

namespace HR.Domain.Entities;

/// <summary>
/// Một giao dịch thanh toán gói dịch vụ đã được cổng thanh toán xác nhận (sổ cái tiền vào).
/// OrderId là duy nhất: webhook gửi lại (retry, replay, gọi song song) không cộng tháng lần hai,
/// còn các đơn khác nhau luôn được ghi nhận dù về theo thứ tự nào.
/// </summary>
public class PaymentTransaction : BaseEntity
{
    public string OrderId { get; set; } = string.Empty;
    public int CompanyId { get; set; }
    public SubscriptionPlan Plan { get; set; }
    public decimal Amount { get; set; }
    public int Months { get; set; }
    public DateTime PaidAt { get; set; } = DateTime.Now;

    public Company Company { get; set; } = null!;
}
