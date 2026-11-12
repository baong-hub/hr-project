using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Domain.Reference;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Jobs.Common;

public static class JobFilteringHelper
{
    /// <summary>Các khoảng lương chuẩn (key trùng với frontend JobFilters). Facet và bộ lọc dùng CHUNG định nghĩa này.</summary>
    public static readonly string[] SalaryBucketKeys = ["under-10m", "10m-20m", "20m-35m", "35m-50m", "above-50m", "negotiable"];

    private const decimal Million = 1_000_000m;

    /// <summary>Lọc theo khoảng lương; nhận key chuẩn và các alias cũ (under_10, 10-15, 30-50, tren-50...).</summary>
    public static IQueryable<Job> ApplySalaryBucket(IQueryable<Job> query, string bucket)
    {
        return bucket.Trim().ToLowerInvariant() switch
        {
            "under-10m" or "under_10" or "<10" or "duoi-10" or "duoi-10m"
                => query.Where(j => j.SalaryTo != null && j.SalaryTo <= 10 * Million),
            "10m-20m" or "10-20" or "10-15" or "15-20"
                => InRange(query, 10 * Million, 20 * Million),
            "20m-35m" or "20-30" or "20-35"
                => InRange(query, 20 * Million, 35 * Million),
            "35m-50m" or "30-50" or "35-50"
                => InRange(query, 35 * Million, 50 * Million),
            "above-50m" or "over-50m" or "over_50" or ">50" or "tren-50"
                => query.Where(j => j.SalaryFrom >= 50 * Million || j.SalaryTo >= 50 * Million),
            "negotiable" or "thoa-thuan"
                => query.Where(j => j.SalaryType == SalaryType.NEGOTIABLE || (j.SalaryFrom == null && j.SalaryTo == null)),
            _ => query
        };
    }

    // Khoảng lương của tin giao với [min, max]; tin không có lương (thỏa thuận) không thuộc khoảng nào
    private static IQueryable<Job> InRange(IQueryable<Job> query, decimal min, decimal max) =>
        query.Where(j => (j.SalaryFrom != null || j.SalaryTo != null)
                         && (j.SalaryFrom <= max || j.SalaryFrom == null)
                         && (j.SalaryTo >= min || j.SalaryTo == null));

    public static List<string> ParseCodes(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput)) return new();

        var list = new List<string>();
        var tokens = rawInput.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);

        foreach (var token in tokens)
        {
            var trimmed = token.Trim();
            if (!string.IsNullOrEmpty(trimmed))
            {
                list.Add(trimmed);
            }
        }

        return list;
    }

    public static List<string> ResolveProvinceCodes(string? provinces, string? province, string? city)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var inputs = new List<string>();
        inputs.AddRange(ParseCodes(provinces));
        inputs.AddRange(ParseCodes(province));
        if (!string.IsNullOrWhiteSpace(city))
        {
            inputs.AddRange(ParseCodes(city));
        }

        foreach (var item in inputs)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            var raw = item.Trim();
            result.Add(raw);

            var matchedCode = AdministrativeReference.MatchProvince(raw);
            if (matchedCode != null)
            {
                result.Add(matchedCode);

                var matchedProvince = AdministrativeReference.Provinces
                    .FirstOrDefault(p => string.Equals(p.Code, matchedCode, StringComparison.OrdinalIgnoreCase));

                if (matchedProvince != null)
                {
                    result.Add(matchedProvince.Code);
                    result.Add(matchedProvince.Name);

                    // Mã viết tắt cũ (HN, HCM, BN...) của dữ liệu seed
                    foreach (var legacyCode in AdministrativeReference.LegacyProvinceCodesOf(matchedProvince.Code))
                    {
                        result.Add(legacyCode);
                    }

                    foreach (var alias in matchedProvince.Aliases)
                    {
                        result.Add(alias);
                    }

                    foreach (var legacy in matchedProvince.LegacyNames)
                    {
                        result.Add(legacy);
                    }
                }
            }
        }

        return result.ToList();
    }

    public static List<string> ResolveCategoryCodes(string? categories, string? category, string? industry)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var inputs = new List<string>();
        inputs.AddRange(ParseCodes(categories));
        inputs.AddRange(ParseCodes(category));
        inputs.AddRange(ParseCodes(industry));

        foreach (var item in inputs)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            var raw = item.Trim();
            result.Add(raw);

            var matchedCode = AdministrativeReference.MatchCategory(raw);
            if (matchedCode != null)
            {
                result.Add(matchedCode);

                var matchedCategory = AdministrativeReference.Categories
                    .FirstOrDefault(c => string.Equals(c.Code, matchedCode, StringComparison.OrdinalIgnoreCase));

                if (matchedCategory != null)
                {
                    result.Add(matchedCategory.Code);
                    result.Add(matchedCategory.Name);

                    // Mã ngành cũ (IT, SALES, MANUFACTURING...) của dữ liệu seed: chọn ngành chuẩn phải ra cả tin mang mã cũ
                    foreach (var legacyCode in AdministrativeReference.LegacyCategoryCodesOf(matchedCategory.Code))
                    {
                        result.Add(legacyCode);
                    }
                }
            }
        }

        return result.ToList();
    }

    public static int? ParsePostedDays(int? days, string? posted)
    {
        if (days.HasValue && days.Value > 0) return days.Value;
        if (string.IsNullOrWhiteSpace(posted)) return null;

        var clean = posted.Trim().ToLowerInvariant();
        if (clean == "24h" || clean == "1d" || clean == "1") return 1;
        if (clean == "3d" || clean == "3") return 3;
        if (clean == "7d" || clean == "7" || clean == "week") return 7;
        if (clean == "30d" || clean == "30" || clean == "month") return 30;

        if (int.TryParse(clean, out var parsed) && parsed > 0) return parsed;
        return null;
    }

    public static IQueryable<Job> ApplyWorkMode(IQueryable<Job> query, string? value)
    {
        var rawMode = value?.Trim();
        if (!string.IsNullOrEmpty(rawMode))
        {
            var cleanMode = rawMode.Replace("-", "").Replace("_", "").ToLowerInvariant();
            if (cleanMode == "onsite" || cleanMode.Contains("vanphong") || cleanMode.Contains("văn phòng"))
            {
                query = query.Where(j => j.WorkMode == WorkMode.ONSITE);
            }
            else if (cleanMode == "hybrid" || cleanMode.Contains("kethop") || cleanMode.Contains("kết hợp"))
            {
                query = query.Where(j => j.WorkMode == WorkMode.HYBRID);
            }
            else if (cleanMode == "remote" || cleanMode.Contains("tuxa") || cleanMode.Contains("từ xa"))
            {
                query = query.Where(j => j.WorkMode == WorkMode.REMOTE);
            }
            else if (Enum.TryParse<WorkMode>(rawMode, true, out var modeEnum))
            {
                query = query.Where(j => j.WorkMode == modeEnum);
            }
        }
        return query;
    }

    public static IQueryable<Job> ApplyEmploymentType(IQueryable<Job> query, string? value)
    {
        var rawType = value?.Trim();
        if (!string.IsNullOrEmpty(rawType))
        {
            var cleanType = rawType.ToLowerInvariant();
            if (cleanType == "full-time" || cleanType == "fulltime" || cleanType.Contains("toàn thời gian"))
            {
                query = query.Where(j => j.EmploymentType.ToLower().Contains("full-time") || j.EmploymentType.ToLower().Contains("fulltime") || j.EmploymentType.ToLower().Contains("toàn thời gian"));
            }
            else if (cleanType == "part-time" || cleanType == "parttime" || cleanType.Contains("bán thời gian"))
            {
                query = query.Where(j => j.EmploymentType.ToLower().Contains("part-time") || j.EmploymentType.ToLower().Contains("bán thời gian"));
            }
            else if (cleanType == "contract" || cleanType.Contains("hợp đồng"))
            {
                query = query.Where(j => j.EmploymentType.ToLower().Contains("contract") || j.EmploymentType.ToLower().Contains("hợp đồng"));
            }
            else if (cleanType == "internship" || cleanType.Contains("thực tập"))
            {
                query = query.Where(j => j.EmploymentType.ToLower().Contains("intern") || j.EmploymentType.ToLower().Contains("thực tập"));
            }
            else
            {
                query = query.Where(j => j.EmploymentType.ToLower().Contains(cleanType));
            }
        }
        return query;
    }

    public static IQueryable<Job> ApplyExperienceLevel(IQueryable<Job> query, string? value)
    {
        var rawLevel = value?.Trim();
        if (!string.IsNullOrEmpty(rawLevel))
        {
            var l = rawLevel.ToLowerInvariant();
            if (l == "intern" || l.Contains("thực tập"))
            {
                query = query.Where(j => j.ExperienceLevel.ToLower().Contains("thực tập") || j.ExperienceLevel.ToLower().Contains("intern"));
            }
            else if (l == "fresher" || l.Contains("mới tốt nghiệp") || l.Contains("không yêu cầu"))
            {
                query = query.Where(j => j.ExperienceLevel.ToLower().Contains("fresher") || j.ExperienceLevel.ToLower().Contains("mới") || j.ExperienceLevel.ToLower().Contains("không yêu cầu") || j.ExperienceLevel.ToLower().Contains("dưới 1 năm"));
            }
            else if (l == "junior" || l.Contains("1-2") || l.Contains("1 - 2"))
            {
                query = query.Where(j => j.ExperienceLevel.ToLower().Contains("junior") || j.ExperienceLevel.ToLower().Contains("1-2") || j.ExperienceLevel.ToLower().Contains("1 - 2") || j.ExperienceLevel.ToLower().Contains("1-3") || j.ExperienceLevel.ToLower().Contains("1 - 3") || j.ExperienceYearsMin == 1 || j.ExperienceYearsMin == 2);
            }
            else if (l == "middle" || l.Contains("2-4") || l.Contains("3-5"))
            {
                query = query.Where(j => j.ExperienceLevel.ToLower().Contains("middle") || j.ExperienceLevel.ToLower().Contains("2-4") || j.ExperienceLevel.ToLower().Contains("3-5") || j.ExperienceYearsMin == 3 || j.ExperienceYearsMin == 4);
            }
            else if (l == "senior" || l.Contains("5+"))
            {
                // Không dùng Contains("5"): "3-5 năm" không phải Senior 5+ năm
                query = query.Where(j => j.ExperienceLevel.ToLower().Contains("senior") || j.ExperienceLevel.ToLower().Contains("5+") || j.ExperienceLevel.ToLower().Contains("trên 5") || j.ExperienceYearsMin >= 5);
            }
            else if (l == "lead" || l.Contains("trưởng nhóm") || l.Contains("leader"))
            {
                query = query.Where(j => j.ExperienceLevel.ToLower().Contains("lead") || j.ExperienceLevel.ToLower().Contains("trưởng nhóm") || j.Title.ToLower().Contains("lead"));
            }
            else if (l == "manager" || l.Contains("quản lý") || l.Contains("giám đốc"))
            {
                query = query.Where(j => j.ExperienceLevel.ToLower().Contains("manager") || j.ExperienceLevel.ToLower().Contains("quản lý") || j.Title.ToLower().Contains("trưởng phòng") || j.Title.ToLower().Contains("giám đốc") || j.Title.ToLower().Contains("manager") || j.Title.ToLower().Contains("quản lý") || j.Title.ToLower().Contains("director"));
            }
            else
            {
                query = query.Where(j => j.ExperienceLevel.ToLower().Contains(l));
            }
        }
        return query;
    }

    // Người dùng gõ CÓ dấu ("Tự", "Ô tô") => so khớp phân biệt dấu (vẫn không phân biệt hoa/thường), nếu không thì
    // collation mặc định ai_ci biến "tự" thành "tu" và khớp gần như mọi tin. Gõ KHÔNG dấu ("ha noi") vẫn khớp mọi dạng có dấu.
    private const string AccentSensitiveCollation = "utf8mb4_0900_as_ci";

    private static bool HasVietnameseDiacritics(string text) =>
        text.Any(c => c > 127 && char.IsLetter(c)); // chữ tiếng Việt ngoài ASCII đều là chữ có dấu (á, ư, đ...)

    private static Expression<Func<Job, bool>> ShortFieldsContain(string t, bool accentSensitive) =>
        accentSensitive ? ShortFieldsContainAccent(t) : ShortFieldsContain(t);

    private static Expression<Func<Job, bool>> AnyFieldContains(string t, bool accentSensitive) =>
        accentSensitive ? AnyFieldContainsAccent(t) : AnyFieldContains(t);

    private static Expression<Func<Job, bool>> ShortFieldsContainAccent(string t) => j =>
        EF.Functions.Collate(j.Title, AccentSensitiveCollation).Contains(t) ||
        (j.Category != null && EF.Functions.Collate(j.Category, AccentSensitiveCollation).Contains(t)) ||
        (j.Department != null && EF.Functions.Collate(j.Department, AccentSensitiveCollation).Contains(t)) ||
        (j.City != null && EF.Functions.Collate(j.City, AccentSensitiveCollation).Contains(t)) ||
        (j.Office != null && EF.Functions.Collate(j.Office, AccentSensitiveCollation).Contains(t)) ||
        (j.Company != null && EF.Functions.Collate(j.Company.Name, AccentSensitiveCollation).Contains(t));

    private static Expression<Func<Job, bool>> AnyFieldContainsAccent(string t) => j =>
        EF.Functions.Collate(j.Title, AccentSensitiveCollation).Contains(t) ||
        (j.Category != null && EF.Functions.Collate(j.Category, AccentSensitiveCollation).Contains(t)) ||
        (j.Department != null && EF.Functions.Collate(j.Department, AccentSensitiveCollation).Contains(t)) ||
        (j.City != null && EF.Functions.Collate(j.City, AccentSensitiveCollation).Contains(t)) ||
        (j.Office != null && EF.Functions.Collate(j.Office, AccentSensitiveCollation).Contains(t)) ||
        (j.Company != null && EF.Functions.Collate(j.Company.Name, AccentSensitiveCollation).Contains(t)) ||
        EF.Functions.Collate(j.Description, AccentSensitiveCollation).Contains(t) ||
        EF.Functions.Collate(j.Requirements, AccentSensitiveCollation).Contains(t);

    // Từ khóa nằm trong các trường ngắn của tin
    private static Expression<Func<Job, bool>> ShortFieldsContain(string t) => j =>
        j.Title.ToLower().Contains(t) ||
        (j.Category != null && j.Category.ToLower().Contains(t)) ||
        (j.Department != null && j.Department.ToLower().Contains(t)) ||
        (j.City != null && j.City.ToLower().Contains(t)) ||
        (j.Office != null && j.Office.ToLower().Contains(t)) ||
        (j.Company != null && j.Company.Name.ToLower().Contains(t));

    // Từ khóa nằm ở bất kỳ trường nào (kể cả mô tả, yêu cầu/kỹ năng)
    private static Expression<Func<Job, bool>> AnyFieldContains(string t) => j =>
        j.Title.ToLower().Contains(t) ||
        (j.Category != null && j.Category.ToLower().Contains(t)) ||
        (j.Department != null && j.Department.ToLower().Contains(t)) ||
        (j.City != null && j.City.ToLower().Contains(t)) ||
        (j.Office != null && j.Office.ToLower().Contains(t)) ||
        (j.Company != null && j.Company.Name.ToLower().Contains(t)) ||
        j.Description.ToLower().Contains(t) ||
        j.Requirements.ToLower().Contains(t);

    private static Expression<Func<Job, bool>> Combine(
        Expression<Func<Job, bool>> left,
        Expression<Func<Job, bool>> right,
        Func<Expression, Expression, BinaryExpression> op)
    {
        var param = left.Parameters[0];
        var rightBody = new ReplaceParameterVisitor(right.Parameters[0], param).Visit(right.Body)!;
        return Expression.Lambda<Func<Job, bool>>(op(left.Body, rightBody), param);
    }

    private sealed class ReplaceParameterVisitor(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }

    public static IQueryable<Job> ApplyCommonFilters(
        IQueryable<Job> query,
        string? search,
        string? q,
        string? provinces,
        string? province,
        string? city,
        string? categories,
        string? category,
        string? industry,
        string? workMode,
        string? mode,
        string? employmentType,
        string? type,
        string? experienceLevel,
        string? level,
        decimal? salaryFrom,
        decimal? salaryTo,
        string? salary,
        int? postedWithinDays,
        string? posted,
        bool? isFeatured,
        bool? isUrgent,
        DateTime now
    )
    {
        // 1. Enhanced Full-Text Keyword search
        var kw = (search ?? q)?.Trim();
        if (!string.IsNullOrEmpty(kw))
        {
            // So khớp theo collation cột (utf8mb4_0900_ai_ci): không phân biệt hoa/thường & dấu ("ha noi" khớp "Hà Nội").
            // Mỗi từ là một tham số vô hướng; trước đây tokens.All(...) bị dịch qua JSON_TABLE (collation nhị phân)
            // nên "ha noi" không ra kết quả còn "kỹ sư" lại khớp lung tung.
            var lowerKw = kw.ToLower();
            var tokens = lowerKw.Split(new[] { ' ', ',', '+', '-', '/', '(', ')' }, StringSplitOptions.RemoveEmptyEntries)
                                .Where(t => t.Length > 1)
                                .Distinct()
                                .Take(8)
                                .ToList();

            var accent = HasVietnameseDiacritics(kw);
            if (tokens.Count <= 1)
            {
                // Cả cụm (không lấy riêng 1 từ còn lại): "Ô Tô" bỏ "ô" (1 ký tự) thì chỉ còn "tô" => khớp lan man
                query = query.Where(AnyFieldContains(lowerKw, accent));
            }
            else
            {
                // Cả cụm ở bất kỳ trường nào, HOẶC mọi từ đều có trong các trường ngắn (tiêu đề, ngành, phòng ban,
                // địa điểm, công ty). Không AND từng âm tiết trên cả mô tả: "kỹ sư" sẽ khớp "kỹ năng ... sử dụng".
                Expression<Func<Job, bool>> allTokens = ShortFieldsContain(tokens[0], accent);
                foreach (var token in tokens.Skip(1))
                {
                    allTokens = Combine(allTokens, ShortFieldsContain(token, accent), Expression.AndAlso);
                }
                query = query.Where(Combine(AnyFieldContains(lowerKw, accent), allTokens, Expression.OrElse));
            }
        }

        // 2. Province filter
        var provinceCodes = ResolveProvinceCodes(provinces, province, city);
        if (provinceCodes.Count > 0)
        {
            var codeSet = provinceCodes.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
            query = query.Where(j =>
                (j.ProvinceCode != null && codeSet.Contains(j.ProvinceCode)) ||
                (j.City != null && codeSet.Contains(j.City)) ||
                (j.Office != null && codeSet.Contains(j.Office))
            );
        }

        // 3. Category / Industry filter
        var categoryCodes = ResolveCategoryCodes(categories, category, industry);
        if (categoryCodes.Count > 0)
        {
            var codeSet = categoryCodes.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().ToList();
            query = query.Where(j =>
                (j.CategoryCode != null && codeSet.Contains(j.CategoryCode)) ||
                (j.Category != null && codeSet.Contains(j.Category))
            );
        }

        // 4-6. Chế độ / hình thức / kinh nghiệm (dùng chung với facet để số đếm khớp kết quả)
        query = ApplyWorkMode(query, workMode ?? mode);
        query = ApplyEmploymentType(query, employmentType ?? type);
        query = ApplyExperienceLevel(query, experienceLevel ?? level);

        // 7. Salary filter
        if (salaryFrom.HasValue)
        {
            query = query.Where(j => j.SalaryTo >= salaryFrom.Value || j.SalaryTo == null);
        }

        if (salaryTo.HasValue)
        {
            query = query.Where(j => j.SalaryFrom <= salaryTo.Value || j.SalaryFrom == null);
        }

        if (!string.IsNullOrWhiteSpace(salary))
        {
            query = ApplySalaryBucket(query, salary);
        }


        // 8. PostedWithinDays
        var days = ParsePostedDays(postedWithinDays, posted);
        if (days.HasValue)
        {
            var threshold = now.AddDays(-days.Value);
            query = query.Where(j => j.CreatedAt >= threshold);
        }

        // 9. IsFeatured
        if (isFeatured.HasValue && isFeatured.Value)
        {
            query = query.Where(j => j.IsFeatured && (j.FeaturedUntil == null || j.FeaturedUntil > now));
        }

        // 10. IsUrgent
        if (isUrgent.HasValue && isUrgent.Value)
        {
            query = query.Where(j => j.IsUrgent && (j.UrgentUntil == null || j.UrgentUntil > now));
        }

        return query;
    }
}
