using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Application.Subscriptions.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Domain.Rules;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Subscriptions.Queries.GetCurrentSubscription;

public record GetCurrentSubscriptionQuery : IRequest<CompanySubscriptionStatusDto>;

public class GetCurrentSubscriptionQueryHandler(
    IApplicationDbContext context,
    ICurrentUserService currentUserService) : IRequestHandler<GetCurrentSubscriptionQuery, CompanySubscriptionStatusDto>
{
    public async Task<CompanySubscriptionStatusDto> Handle(GetCurrentSubscriptionQuery request, CancellationToken cancellationToken)
    {
        var userId = currentUserService.UserId;
        var employer = await context.Employers
            .Include(e => e.Company)
            .FirstOrDefaultAsync(e => e.UserId == userId && e.DeletedAt == null, cancellationToken);

        if (employer == null)
        {
            throw new NotFoundException("EMPLOYER_NOT_FOUND", "Không tìm thấy thông tin nhà tuyển dụng liên kết với tài khoản này.");
        }

        if (!employer.CompanyId.HasValue)
        {
            throw new BadRequestException("COMPANY_REQUIRED", "Tài khoản tuyển dụng chưa được liên kết với hồ sơ doanh nghiệp.");
        }

        var companyId = employer.CompanyId.Value;
        // [BUG-SUB-02] Không Include(Company): query filter DeletedAt của Company sẽ ẩn gói của công ty đã xoá mềm
        // và mỗi lần gọi lại tạo thêm 1 gói FREE
        var sub = await context.CompanySubscriptions
            .FirstOrDefaultAsync(s => s.CompanyId == companyId && s.DeletedAt == null, cancellationToken);

        if (sub == null)
        {
            // Tự động khởi tạo gói FREE mặc định
            sub = new CompanySubscription
            {
                CompanyId = companyId,
                PlanName = SubscriptionPlan.FREE,
                MaxJobs = SubscriptionPlanCatalog.Free.MaxJobs,
                MaxCvViews = SubscriptionPlanCatalog.Free.MaxCvViews,
                MaxRecruiters = SubscriptionPlanCatalog.Free.MaxRecruiters,
                AiScreening = SubscriptionPlanCatalog.Free.AiScreening,
                StartDate = DateTime.Now,
                EndDate = DateTime.Now.AddYears(1)
            };
            context.CompanySubscriptions.Add(sub);
            await context.SaveChangesAsync(cancellationToken);
        }

        // Cùng định nghĩa với kiểm tra hạn mức khi đăng tin (đã đăng + chờ duyệt + tạm dừng)
        var activeJobCount = await context.CountOpenJobsAsync(companyId, cancellationToken);
        var cvViewsThisMonth = await context.CountCvUnlocksThisMonthAsync(companyId, cancellationToken);
        // Hạn mức thực tế đang áp dụng: gói hết hạn thì về hạn mức FREE
        var effective = await context.GetEffectivePlanAsync(companyId, cancellationToken);

        var isExpired = sub.EndDate < DateTime.Today; // EndDate là cột date: còn hiệu lực hết ngày EndDate
        var daysRemaining = isExpired ? 0 : (int)(sub.EndDate - DateTime.Now).TotalDays;

        return new CompanySubscriptionStatusDto
        {
            Id = sub.Id,
            CompanyId = sub.CompanyId,
            CompanyName = employer.Company?.Name ?? "Doanh nghiệp",
            PlanName = sub.PlanName,
            MaxJobs = effective.MaxJobs,
            CurrentJobCount = activeJobCount,
            MaxCvViews = effective.MaxCvViews,
            CurrentCvViews = cvViewsThisMonth,
            MaxRecruiters = effective.MaxRecruiters,
            AiScreening = effective.AiScreening,
            StartDate = sub.StartDate,
            EndDate = sub.EndDate,
            IsActive = !isExpired,
            DaysRemaining = daysRemaining
        };
    }
}
