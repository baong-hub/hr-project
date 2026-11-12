using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.Jobs.Common;
using HR.Application.Jobs.Dtos;
using HR.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Jobs.Queries.GetJobs;

public class GetJobsQueryHandler : IRequestHandler<GetJobsQuery, PagedResult<JobDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly ICacheService _cacheService;

    public GetJobsQueryHandler(IApplicationDbContext context, ICurrentUserService currentUserService, ICacheService cacheService)
    {
        _context = context;
        _currentUserService = currentUserService;
        _cacheService = cacheService;
    }

    public async Task<PagedResult<JobDto>> Handle(GetJobsQuery request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        var user = await _context.Users
            .AsNoTracking()
            .Include(u => u.UserRoles)
                .ThenInclude(ur => ur.Role)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        var roles = user?.UserRoles.Select(ur => ur.Role.Name).ToList() ?? [];
        var isSuperAdmin = roles.Contains("Super Admin") || user?.Username == "admin";
        var isEmployer = roles.Contains("Nhà tuyển dụng");

        // view=public (trang /jobs, trang chủ): NTD/Admin cũng chỉ thấy bảng tin công khai như ứng viên
        var publicView = string.Equals(request.View?.Trim(), "public", StringComparison.OrdinalIgnoreCase);
        if (publicView)
        {
            isSuperAdmin = false;
            isEmployer = false;
        }

        // Public guest / candidate caching
        string? cacheKey = null;
        if (!isSuperAdmin && !isEmployer)
        {
            // Key phải chứa MỌI tham số lọc (record ToString liệt kê toàn bộ property),
            // nếu thiếu thì người lọc theo lương/kinh nghiệm... sẽ nhận kết quả cache của bộ lọc khác
            cacheKey = $"jobs:public:{request}";
            var cachedResult = await _cacheService.GetAsync<PagedResult<JobDto>>(cacheKey, cancellationToken);
            if (cachedResult != null)
            {
                return cachedResult;
            }
        }

        var query = _context.Jobs
            .Include(j => j.Company)
            .Include(j => j.Employer)
            .AsNoTracking();

        if (isSuperAdmin)
        {
            if (!string.IsNullOrWhiteSpace(request.Status) && Enum.TryParse<JobStatus>(request.Status, true, out var statusEnum))
            {
                query = query.Where(j => j.Status == statusEnum);
            }
        }
        else if (isEmployer)
        {
            var employer = await _context.Employers
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.UserId == userId, cancellationToken);
            if (employer != null)
            {
                query = query.Where(j => j.CompanyId == employer.CompanyId);
            }
            else
            {
                query = query.Where(j => false);
            }

            if (!string.IsNullOrWhiteSpace(request.Status) && Enum.TryParse<JobStatus>(request.Status, true, out var statusEnum))
            {
                query = query.Where(j => j.Status == statusEnum);
            }
        }
        else
        {
            // Public / Candidate can only see PUBLISHED jobs còn hạn nộp
            // (không chờ worker 15 phút đổi sang EXPIRED: tránh ứng viên nộp vào tin đã hết hạn rồi bị từ chối)
            var today = DateTime.Today;
            query = query.Where(j => j.Status == JobStatus.PUBLISHED && j.ExpiredAt >= today);
        }

        // Tin của một công ty (trang hồ sơ / cổng tuyển dụng doanh nghiệp)
        if (request.CompanyId.HasValue)
        {
            query = query.Where(j => j.CompanyId == request.CompanyId.Value);
        }

        var now = DateTime.Now;

        // Trang quản lý (NTD/Admin): ô tìm "tiêu đề, mã tin" nhận mã tin dạng JOB-0004 / #4 / 4
        var search = !string.IsNullOrWhiteSpace(request.Search) ? request.Search : request.Q;
        if ((isSuperAdmin || isEmployer) && TryParseJobCode(search, out var jobId))
        {
            query = query.Where(j => j.Id == jobId);
            search = null;
        }

        // Apply clean, normalized filtering
        query = JobFilteringHelper.ApplyCommonFilters(
            query,
            search,
            null,
            request.Provinces,
            request.Province,
            request.City,
            request.Categories,
            request.Category,
            request.Industry,
            request.WorkMode,
            request.Mode,
            request.EmploymentType,
            request.Type,
            request.ExperienceLevel,
            request.Level,
            request.SalaryFrom,
            request.SalaryTo,
            request.Salary,
            request.PostedWithinDays,
            request.Posted,
            request.IsFeatured,
            request.IsUrgent,
            now
        );

        var total = await query.CountAsync(cancellationToken);

        // Sorting
        var sortMode = (request.Sort ?? "newest").Trim().ToLowerInvariant();
        if (sortMode == "newest")
        {
            query = query.OrderByDescending(j => j.CreatedAt);
        }
        else if (sortMode == "featured")
        {
            query = query
                .OrderByDescending(j => j.IsFeatured && (j.FeaturedUntil == null || j.FeaturedUntil > now))
                .ThenByDescending(j => j.Company != null && j.Company.IsVerified)
                .ThenByDescending(j => j.SalaryTo ?? j.SalaryFrom ?? 0)
                .ThenByDescending(j => j.CreatedAt);
        }
        else if (sortMode == "urgent")
        {
            query = query
                .OrderByDescending(j => j.IsUrgent && (j.UrgentUntil == null || j.UrgentUntil > now))
                .ThenBy(j => j.ExpiredAt)
                .ThenByDescending(j => j.CreatedAt);
        }
        else if (sortMode == "salary_desc" || sortMode == "salary")
        {
            query = query
                .OrderByDescending(j => j.SalaryTo ?? j.SalaryFrom ?? 0)
                .ThenByDescending(j => j.CreatedAt);
        }
        else if (sortMode == "deadline_asc" || sortMode == "deadline")
        {
            // Hạn nộp gần nhất trước
            query = query
                .OrderBy(j => j.ExpiredAt)
                .ThenByDescending(j => j.CreatedAt);
        }
        else if (sortMode == "relevance")
        {
            var kw = search?.Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(kw))
            {
                query = query
                    .OrderByDescending(j => j.Title.ToLower().Contains(kw))
                    .ThenByDescending(j => j.CreatedAt);
            }
            else
            {
                query = query.OrderByDescending(j => j.CreatedAt);
            }
        }
        else
        {
            // Default: featured first, then urgent, then priority, then newest created
            query = query
                .OrderByDescending(j => j.IsFeatured && (j.FeaturedUntil == null || j.FeaturedUntil > now))
                .ThenByDescending(j => j.IsUrgent && (j.UrgentUntil == null || j.UrgentUntil > now))
                .ThenByDescending(j => j.PriorityOrder)
                .ThenByDescending(j => j.CreatedAt);
        }

        var page = request.Page > 0 ? request.Page : 1;
        var pageSize = request.PageSize > 0 ? Math.Min(request.PageSize, 200) : 10; // chặn pageSize lớn kéo cả bảng

        var rawItems = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var items = rawItems.Select(j => new JobDto(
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
            j.RiskScore,
            j.FraudWarningFlags,
            j.ModerationStatus,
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
            j.HiredCount,
            j.ProvinceCode,
            j.CategoryCode
        )).ToList();

        var result = new PagedResult<JobDto>
        {
            Items = items,
            Meta = new PagingMeta { Page = page, PageSize = pageSize, Total = total }
        };

        if (!string.IsNullOrEmpty(cacheKey))
        {
            await _cacheService.SetAsync(cacheKey, result, TimeSpan.FromMinutes(2), cancellationToken);
        }

        return result;
    }

    private static bool TryParseJobCode(string? input, out int id)
    {
        id = 0;
        var raw = input?.Trim();
        if (string.IsNullOrEmpty(raw)) return false;
        if (raw.StartsWith("JOB-", StringComparison.OrdinalIgnoreCase)) raw = raw[4..];
        else if (raw.StartsWith("JOB", StringComparison.OrdinalIgnoreCase)) raw = raw[3..];
        else if (raw.StartsWith('#')) raw = raw[1..];
        return int.TryParse(raw, out id) && id > 0;
    }
}
