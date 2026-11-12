using System;

namespace HR.Domain.Entities;

/// <summary>
/// Doanh nghiệp đã mở khóa thông tin liên hệ + CV của một ứng viên (trừ 1 lượt "xem hồ sơ" theo gói dịch vụ).
/// Mỗi cặp (công ty, ứng viên) chỉ tính một lần.
/// </summary>
public class CandidateContactUnlock
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public int CandidateId { get; set; }
    public int UnlockedByUserId { get; set; }
    public DateTime UnlockedAt { get; set; }

    public Company Company { get; set; } = null!;
    public Candidate Candidate { get; set; } = null!;
}
