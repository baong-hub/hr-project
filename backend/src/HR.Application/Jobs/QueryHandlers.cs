using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Domain.Enums;
using HR.Application.Jobs.Dtos;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Jobs;

public class GetJobByIdQueryHandler(IApplicationDbContext context, ICurrentUserService currentUserService) 
    : IRequestHandler<GetJobByIdQuery, JobDto?>
{
    public async Task<JobDto?> Handle(GetJobByIdQuery request, CancellationToken cancellationToken)
    {
        var j = await context.Jobs
            .AsNoTracking()
            .Include(j => j.Company)
            .Include(j => j.Employer)
            .FirstOrDefaultAsync(x => x.Id == request.Id && x.DeletedAt == null, cancellationToken);

        if (j == null) return null;

        // Tin chưa xuất bản (nháp, chờ duyệt, bị từ chối...) và dữ liệu kiểm duyệt gian lận: chỉ Admin / NTD của công ty
        var isPrivileged = await context.IsCompanyRecruiterAsync(currentUserService, j.CompanyId, cancellationToken);
        if (j.Status != JobStatus.PUBLISHED && j.Status != JobStatus.EXPIRED && j.Status != JobStatus.CLOSED && !isPrivileged)
            return null;

        var now = DateTime.Now;
        return new JobDto(
            j.Id,
            j.EmployerId,
            j.Company?.Name ?? "Hệ thống HR",
            j.Company?.LogoUrl,
            j.Title,
            j.Description,
            j.Requirements,
            j.Benefits,
            j.SalaryFrom,
            j.SalaryTo,
            j.City,
            j.Status.ToString(),
            j.ExpiredAt,
            j.CreatedAt,
            j.IsFeatured && (j.FeaturedUntil == null || j.FeaturedUntil > now),
            j.FeaturedUntil,
            j.IsUrgent && (j.UrgentUntil == null || j.UrgentUntil > now),
            j.UrgentUntil,
            isPrivileged ? j.RiskScore : 0,
            isPrivileged ? j.FraudWarningFlags : null,
            isPrivileged ? j.ModerationStatus : "APPROVED",
            j.CompanyId,
            j.Department,
            j.Category,
            j.EmploymentType,
            j.Country,
            j.District,
            j.Office,
            j.WorkMode.ToString(),
            j.SalaryType.ToString(),
            j.ExperienceLevel,
            j.ExperienceYearsMin,
            j.Education,
            j.ProbationDuration,
            j.Openings,
            j.HiredCount
        );
    }
}
