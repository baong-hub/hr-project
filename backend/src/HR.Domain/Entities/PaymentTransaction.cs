using System;
using HR.Domain.Enums;

namespace HR.Domain.Entities;

public class PaymentTransaction : BaseEntity
{
    public string OrderId { get; set; } = string.Empty;
    public int CompanyId { get; set; }
    public SubscriptionPlan PlanName { get; set; }
    public int Months { get; set; }
    public decimal Amount { get; set; }
    public string Status { get; set; } = "PAID";
    public DateTime PaidAt { get; set; }

    public Company Company { get; set; } = null!;
}
