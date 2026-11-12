using HR.Domain.Enums;

namespace HR.Domain.Rules;

/// <summary>
/// Quy tắc vòng đời hồ sơ ứng tuyển, dùng chung cho mọi nơi ghi Application.Status.
/// APPLIED → SCREENING → SHORTLISTED → INTERVIEW → OFFER → HIRED; được nhảy tiến trong pipeline,
/// được REJECTED từ mọi trạng thái chưa kết thúc. HIRED / REJECTED / WITHDRAWN là trạng thái cuối.
/// </summary>
public static class ApplicationStatusRules
{
    private static readonly ApplicationStatus[] Pipeline =
    [
        ApplicationStatus.APPLIED,
        ApplicationStatus.SCREENING,
        ApplicationStatus.SHORTLISTED,
        ApplicationStatus.INTERVIEW,
        ApplicationStatus.OFFER,
        ApplicationStatus.HIRED
    ];

    public static bool IsFinal(ApplicationStatus status) =>
        status is ApplicationStatus.HIRED or ApplicationStatus.REJECTED or ApplicationStatus.WITHDRAWN;

    public static bool CanTransition(ApplicationStatus from, ApplicationStatus to)
    {
        if (from == to) return true;
        if (IsFinal(from)) return false;
        if (to is ApplicationStatus.REJECTED or ApplicationStatus.WITHDRAWN) return true;

        // Tuyển dụng chính thức chỉ sau khi đã phỏng vấn / gửi offer
        if (to == ApplicationStatus.HIRED)
            return from is ApplicationStatus.INTERVIEW or ApplicationStatus.OFFER;

        // Chỉ đi tiến trong pipeline (không lùi: tránh mở lại hồ sơ đã qua vòng)
        return Array.IndexOf(Pipeline, to) > Array.IndexOf(Pipeline, from);
    }
}
