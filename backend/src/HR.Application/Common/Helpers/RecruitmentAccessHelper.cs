using HR.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Common.Helpers;

public static class RecruitmentAccessHelper
{
    /// <summary>
    /// User hiện tại có được xem dữ liệu tuyển dụng (đơn ứng tuyển, thư mời...) giữa ứng viên và công ty này không:
    /// Admin, chính ứng viên đó (Candidate.Id == UserId), hoặc nhà tuyển dụng thuộc công ty đăng tin.
    /// </summary>
    public static async Task<bool> CanAccessCandidateRecordAsync(
        this IApplicationDbContext context,
        ICurrentUserService currentUser,
        int candidateId,
        int? companyId,
        CancellationToken cancellationToken)
    {
        if (currentUser.IsAdmin) return true;

        var userId = currentUser.UserId;
        if (userId <= 0) return false;
        if (candidateId == userId) return true;

        return companyId.HasValue && await context.Employers
            .AnyAsync(e => e.UserId == userId && e.CompanyId == companyId, cancellationToken);
    }

    /// <summary>
    /// Chỉ Admin hoặc nhà tuyển dụng thuộc công ty này (thao tác phía tuyển dụng: tạo/hủy offer, đánh giá AI, mời ứng viên...).
    /// </summary>
    public static async Task<bool> IsCompanyRecruiterAsync(
        this IApplicationDbContext context,
        ICurrentUserService currentUser,
        int? companyId,
        CancellationToken cancellationToken)
    {
        if (currentUser.IsAdmin) return true;

        var userId = currentUser.UserId;
        return userId > 0 && companyId.HasValue && await context.Employers
            .AnyAsync(e => e.UserId == userId && e.CompanyId == companyId, cancellationToken);
    }
}
