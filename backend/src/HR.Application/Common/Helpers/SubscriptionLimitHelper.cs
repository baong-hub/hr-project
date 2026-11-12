using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Enums;
using HR.Domain.Rules;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Common.Helpers;

/// <summary>Áp dụng hạn mức gói dịch vụ của doanh nghiệp (tin đang mở, lượt xem hồ sơ, AI).</summary>
public static class SubscriptionLimitHelper
{
    /// <summary>Các trạng thái tính là "tin đang mở" (chiếm hạn mức đăng tin cùng lúc).</summary>
    // List (không dùng mảng): với C# 14, array.Contains trong LINQ bị gắn vào overload ReadOnlySpan mà EF Core 9 không dịch được
    public static readonly List<JobStatus> OpenJobStatuses = [JobStatus.PUBLISHED, JobStatus.PENDING_REVIEW, JobStatus.PAUSED];

    /// <summary>Gói đang hiệu lực của công ty; hết hạn hoặc chưa đăng ký thì là gói FREE.</summary>
    public static async Task<PlanLimits> GetEffectivePlanAsync(this IApplicationDbContext context, int companyId, CancellationToken cancellationToken)
    {
        var today = DateTime.Today;
        var plan = await context.CompanySubscriptions
            .Where(s => s.CompanyId == companyId && s.EndDate >= today)
            .OrderByDescending(s => s.EndDate)
            .Select(s => (SubscriptionPlan?)s.PlanName)
            .FirstOrDefaultAsync(cancellationToken);

        return plan.HasValue ? SubscriptionPlanCatalog.Get(plan.Value) : SubscriptionPlanCatalog.Free;
    }

    public static Task<int> CountOpenJobsAsync(this IApplicationDbContext context, int companyId, CancellationToken cancellationToken) =>
        context.Jobs.CountAsync(j => j.CompanyId == companyId && j.DeletedAt == null && OpenJobStatuses.Contains(j.Status), cancellationToken);

    /// <summary>Ném lỗi nếu mở thêm 1 tin sẽ vượt hạn mức "tin đăng cùng lúc" của gói.</summary>
    public static async Task EnsureCanOpenJobAsync(this IApplicationDbContext context, int companyId, CancellationToken cancellationToken)
    {
        var plan = await context.GetEffectivePlanAsync(companyId, cancellationToken);
        var openJobs = await context.CountOpenJobsAsync(companyId, cancellationToken);
        if (openJobs >= plan.MaxJobs)
        {
            throw new ForbiddenException("PLAN_JOB_LIMIT_REACHED",
                $"Gói {plan.Plan} cho phép tối đa {plan.MaxJobs} tin đang mở cùng lúc (hiện có {openJobs}). " +
                "Hãy đóng bớt tin hoặc nâng cấp gói dịch vụ.");
        }
    }

    /// <summary>Ném lỗi nếu gói hiện tại không có tính năng AI sàng lọc.</summary>
    public static async Task EnsureAiScreeningAsync(this IApplicationDbContext context, int companyId, CancellationToken cancellationToken)
    {
        var plan = await context.GetEffectivePlanAsync(companyId, cancellationToken);
        if (!plan.AiScreening)
        {
            throw new ForbiddenException("PLAN_AI_NOT_INCLUDED",
                $"Tính năng AI sàng lọc ứng viên không có trong gói {plan.Plan}. Vui lòng nâng cấp lên gói PRO trở lên.");
        }
    }

    /// <summary>Số hồ sơ đã mở khóa trong tháng hiện tại (hạn mức "xem hồ sơ mỗi tháng").</summary>
    public static Task<int> CountCvUnlocksThisMonthAsync(this IApplicationDbContext context, int companyId, CancellationToken cancellationToken)
    {
        var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        return context.CandidateContactUnlocks.CountAsync(u => u.CompanyId == companyId && u.UnlockedAt >= monthStart, cancellationToken);
    }

    /// <summary>Công ty của nhà tuyển dụng đang đăng nhập (null nếu không phải NTD).</summary>
    public static Task<int?> GetCurrentEmployerCompanyIdAsync(this IApplicationDbContext context, ICurrentUserService currentUser, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        return context.Employers.Where(e => e.UserId == userId && e.DeletedAt == null)
            .Select(e => e.CompanyId)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
