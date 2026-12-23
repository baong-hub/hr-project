using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using HR.Application.Jobs.Common;
using HR.Application.SalaryInsights.Dtos;
using HR.Domain.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.SalaryInsights.Queries;

public record GetSalaryInsightsQuery(
    string? Category = null,
    string? Location = null
) : IRequest<SalaryInsightsResultDto>;

/// <summary>
/// Báo cáo lương tính 100% từ tin tuyển dụng thật trên hệ thống (12 tháng gần nhất, có công bố mức lương).
/// Không còn số liệu "chuẩn thị trường" chèn thêm hay số tin cố định: thiếu dữ liệu thì trả số mẫu thật để
/// giao diện hiển thị "chưa đủ dữ liệu".
/// </summary>
public class GetSalaryInsightsHandler : IRequestHandler<GetSalaryInsightsQuery, SalaryInsightsResultDto>
{
    // Tin đã từng được công bố (đang đăng, đã hết hạn, đã đóng, tạm dừng) đều là dữ liệu thị trường hợp lệ
    private static readonly List<JobStatus> MarketStatuses = [JobStatus.PUBLISHED, JobStatus.EXPIRED, JobStatus.CLOSED, JobStatus.PAUSED];

    private static readonly (string Title, int MinYears, int MaxYears)[] LevelBuckets =
    [
        ("Intern / Fresher (< 1 năm)", 0, 0),
        ("Junior (1 - 2 năm)", 1, 2),
        ("Middle (3 - 4 năm)", 3, 4),
        ("Senior (5 - 7 năm)", 5, 7),
        ("Lead / Manager (> 7 năm)", 8, 99),
    ];

    private static readonly (string Skill, string[] Keywords)[] SkillKeywords =
    [
        ("AI / Machine Learning", ["machine learning", " ai ", "llm", "deep learning"]),
        ("DevOps / Cloud", ["devops", "kubernetes", "docker", "aws", "azure", "gcp"]),
        ("React / Frontend", ["react", "next.js", "vue", "angular", "frontend"]),
        (".NET / C#", [".net", "c#", "asp.net"]),
        ("Java / Spring", ["java", "spring"]),
        ("Python", ["python", "django", "fastapi"]),
        ("Node.js", ["node.js", "nodejs", "nestjs"]),
        ("Golang", ["golang", " go "]),
        ("Mobile (Flutter / React Native)", ["flutter", "react native", "android", "ios"]),
        ("Data / SQL", ["sql", "data analyst", "power bi", "data engineer"]),
        ("Marketing / SEO", ["marketing", "seo", "content"]),
        ("Sales / Kinh doanh", ["sales", "kinh doanh", "bán hàng"]),
    ];

    // [BUG-RPT-03] Các từ khoá là tiền tố của từ khác (java ⊂ javascript) phải khớp nguyên từ
    private static readonly HashSet<string> WholeWordKeywords = ["java"];

    private static bool MatchesKeyword(string text, string keyword)
    {
        if (!WholeWordKeywords.Contains(keyword)) return text.Contains(keyword);
        return System.Text.RegularExpressions.Regex.IsMatch(text,
            $@"(?<![\p{{L}}\p{{N}}]){System.Text.RegularExpressions.Regex.Escape(keyword)}(?![\p{{L}}\p{{N}}])",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private readonly IApplicationDbContext _context;

    public GetSalaryInsightsHandler(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<SalaryInsightsResultDto> Handle(GetSalaryInsightsQuery request, CancellationToken cancellationToken)
    {
        var categoryFilter = NormalizeFilter(request.Category);
        var locationFilter = NormalizeFilter(request.Location);
        var since = DateTime.Now.AddMonths(-12);

        var query = _context.Jobs
            .AsNoTracking()
            .Where(j => j.DeletedAt == null && MarketStatuses.Contains(j.Status) && j.CreatedAt >= since);

        // Cùng bộ lọc ngành / tỉnh với trang việc làm: nhận mã (slug) hoặc tên
        query = JobFilteringHelper.ApplyCommonFilters(query,
            search: null, q: null,
            provinces: locationFilter, province: null, city: null,
            categories: categoryFilter, category: null, industry: null,
            workMode: null, mode: null, employmentType: null, type: null,
            experienceLevel: null, level: null, salaryFrom: null, salaryTo: null, salary: null,
            postedWithinDays: null, posted: null, isFeatured: null, isUrgent: null, now: DateTime.Now);

        var jobs = await query
            .Where(j => j.SalaryFrom != null || j.SalaryTo != null)
            .Select(j => new { j.Title, j.Category, j.ExperienceLevel, j.ExperienceYearsMin, j.SalaryFrom, j.SalaryTo, j.Requirements })
            .ToListAsync(cancellationToken);

        var samples = jobs
            .Select(j => new
            {
                j.Title,
                Category = string.IsNullOrWhiteSpace(j.Category) ? "Khác" : j.Category!,
                Years = EstimateYears(j.ExperienceYearsMin, j.ExperienceLevel),
                Salary = MidSalaryMillion(j.SalaryFrom, j.SalaryTo),
                Text = $" {j.Title} {j.Requirements} ".ToLowerInvariant()
            })
            .Where(s => s.Salary.HasValue)
            .Select(s => new { s.Title, s.Category, s.Years, Salary = s.Salary!.Value, s.Text })
            .ToList();

        var all = samples.Select(s => s.Salary).OrderBy(x => x).ToList();

        var byLevel = LevelBuckets
            .Select(b => (b.Title, Values: samples.Where(s => s.Years.HasValue && s.Years >= b.MinYears && s.Years <= b.MaxYears)
                .Select(s => s.Salary).OrderBy(x => x).ToList()))
            .Where(x => x.Values.Count > 0)
            .Select(x => new SalaryBenchmarkDto(x.Title, x.Values.First(), x.Values.Last(),
                Percentile(x.Values, 0.5), Percentile(x.Values, 0.25), Percentile(x.Values, 0.75), x.Values.Count))
            .ToList();

        var byCategory = samples
            .GroupBy(s => s.Category)
            .Select(g => (g.Key, Values: g.Select(s => s.Salary).OrderBy(x => x).ToList()))
            .OrderByDescending(x => x.Values.Count).ThenByDescending(x => Percentile(x.Values, 0.5))
            .Take(6)
            .Select(x => new CategorySalaryDto(x.Key, Percentile(x.Values, 0.5), x.Values.First(), x.Values.Last(), x.Values.Count))
            .ToList();

        var topSkills = SkillKeywords
            .Select(k => (k.Skill, Values: samples.Where(s => k.Keywords.Any(kw => MatchesKeyword(s.Text, kw))).Select(s => s.Salary).OrderBy(x => x).ToList()))
            .Where(x => x.Values.Count > 0)
            .Select(x => new SkillSalaryDto(x.Skill, Percentile(x.Values, 0.5), x.Values.Count))
            .OrderByDescending(x => x.MedianSalaryMillionVnd)
            .Take(8)
            .ToList();

        return new SalaryInsightsResultDto(
            QueryCategory: categoryFilter ?? "Tất cả ngành nghề",
            QueryLocation: locationFilter ?? "Toàn quốc",
            OverallAverageMillionVnd: all.Count > 0 ? Math.Round(all.Average(), 1) : 0,
            OverallMedianMillionVnd: Percentile(all, 0.5),
            OverallP25MillionVnd: Percentile(all, 0.25),
            OverallP75MillionVnd: Percentile(all, 0.75),
            TotalJobsAnalyzed: all.Count,
            ByExperienceLevel: byLevel,
            ByCategory: byCategory,
            TopPayingSkills: topSkills
        );
    }

    private static string? NormalizeFilter(string? value)
    {
        var v = value?.Trim();
        return string.IsNullOrEmpty(v) || v.Equals("all", StringComparison.OrdinalIgnoreCase)
               || v.Equals("tất cả", StringComparison.OrdinalIgnoreCase) || v.Equals("toàn quốc", StringComparison.OrdinalIgnoreCase)
            ? null
            : v;
    }

    /// <summary>Lương giữa khoảng, quy về triệu VNĐ/tháng; bỏ giá trị bất thường.</summary>
    private static decimal? MidSalaryMillion(decimal? from, decimal? to)
    {
        var min = from ?? to ?? 0;
        var max = to ?? from ?? 0;
        var mid = (min + max) / 2m;
        if (mid >= 1_000_000) mid /= 1_000_000m;
        return mid is >= 3 and <= 300 ? Math.Round(mid, 1) : null;
    }

    /// <summary>Số năm kinh nghiệm tối thiểu: ưu tiên trường số, sau đó suy từ mô tả cấp bậc.</summary>
    private static int? EstimateYears(int? yearsMin, string? level)
    {
        if (yearsMin.HasValue) return yearsMin;
        var l = (level ?? string.Empty).ToLowerInvariant();
        if (l.Length == 0) return null;
        if (l.Contains("intern") || l.Contains("fresher") || l.Contains("thực tập") || l.Contains("không yêu cầu") || l.Contains("dưới 1")) return 0;
        if (l.Contains("lead") || l.Contains("manager") || l.Contains("trưởng") || l.Contains("giám đốc")) return 8;
        if (l.Contains("senior") || l.Contains("trên 5")) return 5;
        if (l.Contains("middle") || l.Contains("mid")) return 3;
        if (l.Contains("junior")) return 1;
        var digit = new string(l.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digit, out var years) ? years : null;
    }

    private static decimal Percentile(List<decimal> sorted, double p)
    {
        if (sorted.Count == 0) return 0;
        var index = (int)Math.Floor((sorted.Count - 1) * p);
        return sorted[index];
    }
}
