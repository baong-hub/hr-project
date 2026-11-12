using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using HR.Application.Jobs.Common;
using HR.Application.Jobs.Dtos;
using HR.Domain.Enums;
using HR.Domain.Reference;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Jobs.Queries.GetJobFacets;

public class GetJobFacetsQueryHandler : IRequestHandler<GetJobFacetsQuery, JobFacetsDto>
{
    private static readonly string[] EmploymentTypeKeys = ["full-time", "part-time", "contract", "internship"];
    private static readonly string[] ExperienceLevelKeys = ["intern", "fresher", "junior", "middle", "senior", "lead", "manager"];

    private readonly IApplicationDbContext _context;

    public GetJobFacetsQueryHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<JobFacetsDto> Handle(GetJobFacetsQuery request, CancellationToken cancellationToken)
    {
        var now = DateTime.Now;
        var today = DateTime.Today;

        var baseQuery = _context.Jobs
            .AsNoTracking()
            .Where(j => j.Status == JobStatus.PUBLISHED && j.ExpiredAt >= today);

        // Apply filters requested by client
        baseQuery = JobFilteringHelper.ApplyCommonFilters(
            baseQuery,
            request.Search,
            request.Q,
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

        var totalJobs = await baseQuery.CountAsync(cancellationToken);

        // Khóa facet = đúng giá trị option ở frontend (mã chuẩn tỉnh/ngành, on-site/hybrid/remote, full-time..., intern...)
        // để badge số đếm hiện đúng và khớp số kết quả khi bấm chọn.

        // 1. Tỉnh: gộp mã cũ (HN, HCM...) vào mã chuẩn (ha-noi, ho-chi-minh...)
        var rawProvinceCounts = await baseQuery
            .Where(j => j.ProvinceCode != null)
            .GroupBy(j => j.ProvinceCode!)
            .Select(g => new { Code = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var provinceCounts = rawProvinceCounts
            .GroupBy(x => AdministrativeReference.CanonicalProvinceCode(x.Code), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Count));

        // 2. Ngành: gộp mã cũ (IT, SALES...) vào mã chuẩn (cong-nghe-thong-tin, kinh-doanh-ban-hang...)
        var rawCategoryCounts = await baseQuery
            .Where(j => j.CategoryCode != null)
            .GroupBy(j => j.CategoryCode!)
            .Select(g => new { Code = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var categoryCounts = rawCategoryCounts
            .GroupBy(x => AdministrativeReference.CanonicalCategoryCode(x.Code), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Count));

        // 3. Chế độ làm việc
        var rawModeCounts = await baseQuery
            .GroupBy(j => j.WorkMode)
            .Select(g => new { Mode = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);
        var workModeCounts = rawModeCounts.ToDictionary(
            x => x.Mode switch { WorkMode.ONSITE => "on-site", WorkMode.HYBRID => "hybrid", WorkMode.REMOTE => "remote", _ => x.Mode.ToString().ToLowerInvariant() },
            x => x.Count);

        // 4. Hình thức: đếm bằng đúng bộ lọc ApplyEmploymentType
        var typeCounts = new Dictionary<string, int>();
        foreach (var key in EmploymentTypeKeys)
        {
            typeCounts[key] = await JobFilteringHelper.ApplyEmploymentType(baseQuery, key).CountAsync(cancellationToken);
        }

        // 5. Kinh nghiệm: các mức có thể chồng nhau nên đếm từng mức bằng ApplyExperienceLevel
        var levelCounts = new Dictionary<string, int>();
        foreach (var key in ExperienceLevelKeys)
        {
            levelCounts[key] = await JobFilteringHelper.ApplyExperienceLevel(baseQuery, key).CountAsync(cancellationToken);
        }

        // 6. Salary Ranges: cùng định nghĩa khoảng với bộ lọc (JobFilteringHelper) nên số đếm khớp kết quả khi bấm
        var salaryRanges = new Dictionary<string, int>();
        foreach (var bucket in JobFilteringHelper.SalaryBucketKeys)
        {
            salaryRanges[bucket] = await JobFilteringHelper.ApplySalaryBucket(baseQuery, bucket).CountAsync(cancellationToken);
        }

        return new JobFacetsDto(
            totalJobs,
            provinceCounts,
            categoryCounts,
            salaryRanges,
            levelCounts,
            typeCounts,
            workModeCounts
        );
    }
}
