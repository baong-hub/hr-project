using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Application.Cvs.Dtos;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Domain.Reference;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace HR.Application.Cvs.Queries.SearchCandidates;

public class SearchCandidatesHandler : IRequestHandler<SearchCandidatesQuery, PagedResult<CandidateProfileDto>>
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUserService;
    private readonly IStorageService _storage;

    public SearchCandidatesHandler(IApplicationDbContext context, ICurrentUserService currentUserService, IStorageService storage)
    {
        _context = context;
        _currentUserService = currentUserService;
        _storage = storage;
    }

    public async Task<PagedResult<CandidateProfileDto>> Handle(SearchCandidatesQuery request, CancellationToken cancellationToken)
    {
        // Chỉ lọc trên DB (không Include): dữ liệu đầy đủ chỉ được nạp cho đúng trang kết quả ở bước cuối
        var query = _context.Candidates.AsNoTracking();

        // 1. Chỉ hiển thị ứng viên có visibilityStatus = PUBLIC
        query = query.Where(c => c.VisibilityStatus == CandidateVisibilityStatus.PUBLIC);

        // 2. Lọc theo search (Tên, Mục tiêu nghề nghiệp, Tóm tắt kinh nghiệm, kỹ năng, vị trí / công ty đã làm)
        //    Collation utf8mb4_0900_ai_ci: không phân biệt hoa thường / dấu
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var searchKw = request.Search.Trim().ToLower();
            query = query.Where(c => 
                c.FullName.ToLower().Contains(searchKw) || 
                (c.User != null && c.User.FullName != null && c.User.FullName.ToLower().Contains(searchKw)) ||
                (c.Objective != null && c.Objective.ToLower().Contains(searchKw)) ||
                (c.ExperienceSummary != null && c.ExperienceSummary.ToLower().Contains(searchKw)) ||
                (c.Skills != null && c.Skills.ToLower().Contains(searchKw)) ||
                c.CandidateSkills.Any(cs => cs.Skill.SkillName.ToLower().Contains(searchKw)) ||
                c.Experiences.Any(e => e.Position.ToLower().Contains(searchKw) || e.CompanyName.ToLower().Contains(searchKw))
            );
        }

        // 3. Lọc theo skill (Hỗ trợ nhiều skill phân tách bằng dấu phẩy)
        if (!string.IsNullOrWhiteSpace(request.Skill))
        {
            var skillTokens = request.Skill.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => s.ToLower())
                .ToList();

            foreach (var token in skillTokens)
            {
                var t = token;
                query = query.Where(c => 
                    c.CandidateSkills.Any(cs => cs.Skill.SkillName.ToLower().Contains(t)) ||
                    (c.Skills != null && c.Skills.ToLower().Contains(t))
                );
            }
        }

        // 4. Lọc theo địa điểm: nhận mã tỉnh (ha-noi), tên (Hà Nội) hoặc khóa cũ (hanoi, hcm, haiphong, cantho...)
        //    -> so với mọi tên gọi của tỉnh (tên chính thức, tên khác, tên trước sáp nhập)
        if (!string.IsNullOrWhiteSpace(request.Location))
        {
            var terms = BuildLocationTerms(request.Location);
            var parameter = Expression.Parameter(typeof(Candidate), "c");
            Expression? body = null;
            foreach (var term in terms)
            {
                Expression<Func<Candidate, bool>> one = c =>
                    (c.User != null && c.User.Address != null && c.User.Address.ToLower().Contains(term)) ||
                    (c.Objective != null && c.Objective.ToLower().Contains(term)) ||
                    (c.ExperienceSummary != null && c.ExperienceSummary.ToLower().Contains(term));
                var replaced = new ParameterReplacer(one.Parameters[0], parameter).Visit(one.Body);
                body = body == null ? replaced : Expression.OrElse(body, replaced);
            }
            if (body != null)
            {
                query = query.Where(Expression.Lambda<Func<Candidate, bool>>(body, parameter));
            }
        }

        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);
        query = query.OrderByDescending(c => c.Id); // thứ tự ổn định giữa các trang

        // 5. Xác định id của trang kết quả + tổng số (để giao diện hiện đúng số lượng và phân trang)
        List<int> pageIds;
        int total;
        var hasExperienceFilter = request.MinYearsExp.HasValue || request.MaxYearsExp.HasValue || !string.IsNullOrWhiteSpace(request.Level);
        if (!hasExperienceFilter)
        {
            total = await query.CountAsync(cancellationToken);
            pageIds = await query.Select(c => c.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        }
        else
        {
            // Số năm kinh nghiệm phải tính từ các mốc thời gian: chỉ tải các cột cần thiết (không tải CV, kỹ năng, user)
            var light = await query
                .Select(c => new { c.Id, c.ExperienceSummary, Periods = c.Experiences.Select(e => new { e.StartDate, e.EndDate }).ToList() })
                .ToListAsync(cancellationToken);

            var matchedIds = light
                .Where(x => MatchesExperience(
                    CalculateTotalYears(x.ExperienceSummary, x.Periods.Select(p => (p.StartDate, p.EndDate))), request))
                .Select(x => x.Id)
                .ToList();
            total = matchedIds.Count;
            pageIds = matchedIds.Skip((page - 1) * pageSize).Take(pageSize).ToList();
        }

        if (pageIds.Count == 0) return Paged([], page, pageSize, total);

        // 6. Nạp đầy đủ dữ liệu cho đúng trang (split query: tránh bùng nổ số dòng khi Include nhiều collection)
        var candidates = await _context.Candidates
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.User)
            .Include(c => c.Experiences)
            .Include(c => c.CandidateCvs)
            .Include(c => c.CandidateSkills)
                .ThenInclude(cs => cs.Skill)
            .Where(c => pageIds.Contains(c.Id))
            .ToListAsync(cancellationToken);

        // Thông tin liên hệ + CV chỉ hiện khi công ty đã mở khóa ứng viên (trừ lượt theo gói) hoặc ứng viên đã ứng tuyển vào công ty
        var unlockedIds = await GetUnlockedCandidateIdsAsync(pageIds, cancellationToken);

        var items = candidates
            .OrderBy(c => pageIds.IndexOf(c.Id))
            .Select(c =>
            {
                var totalYears = CalculateTotalYears(c.ExperienceSummary, c.Experiences.Select(e => (e.StartDate, e.EndDate)));
                var latestExp = c.Experiences.OrderByDescending(e => e.EndDate ?? DateTime.MaxValue).ThenByDescending(e => e.StartDate).FirstOrDefault();
                var defaultCv = c.CandidateCvs.FirstOrDefault(cv => cv.IsDefault) ?? c.CandidateCvs.OrderByDescending(cv => cv.Id).FirstOrDefault();

                var skills = c.CandidateSkills.Select(cs => cs.Skill.SkillName).Distinct().ToList();
                if (!string.IsNullOrWhiteSpace(c.Skills))
                {
                    foreach (var s in c.Skills.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (!skills.Contains(s, StringComparer.OrdinalIgnoreCase)) skills.Add(s);
                    }
                }

                var unlocked = unlockedIds == null || unlockedIds.Contains(c.Id);
                var cvUrl = unlocked ? defaultCv?.FileUrl : null;
                return new CandidateProfileDto(
                    c.Id,
                    string.IsNullOrWhiteSpace(c.FullName) ? (c.User?.FullName ?? "Ứng viên") : c.FullName,
                    c.AvatarUrl ?? c.User?.AvatarUrl,
                    c.Gender?.ToString(),
                    c.BirthDate,
                    c.Objective,
                    skills,
                    c.VisibilityStatus.ToString(),
                    c.ExperienceSummary,
                    latestExp?.Position,
                    latestExp?.CompanyName,
                    totalYears,
                    c.User?.Address,
                    cvUrl,
                    defaultCv?.CvTitle,
                    unlocked ? c.User?.Email : null,
                    unlocked ? (c.User?.PhoneNumber ?? c.User?.Phone) : null,
                    unlocked,
                    _storage.IsFileMissing(cvUrl)
                );
            })
            .ToList();

        return Paged(items, page, pageSize, total);
    }

    private static PagedResult<CandidateProfileDto> Paged(List<CandidateProfileDto> items, int page, int pageSize, int total) => new()
    {
        Items = items,
        Meta = new PagingMeta { Page = page, PageSize = pageSize, Total = total }
    };

    /// <summary>
    /// Mọi tên gọi (chữ thường) của tỉnh được chọn để so với địa chỉ. Bỏ viết tắt 2 ký tự (hn, dn...) vì dễ khớp nhầm.
    /// Không nhận diện được tỉnh thì dùng nguyên văn người dùng nhập.
    /// </summary>
    private static List<string> BuildLocationTerms(string location)
    {
        var raw = location.Trim();
        var legacyKey = raw.ToLowerInvariant() switch
        {
            "hanoi" or "hn" => "ha-noi",
            "hcm" or "tphcm" => "ho-chi-minh",
            "danang" or "dn" => "da-nang",
            "haiphong" or "hp" => "hai-phong",
            "cantho" or "ct" => "can-tho",
            _ => null
        };
        var code = legacyKey ?? AdministrativeReference.MatchProvince(raw);
        var province = code == null ? null : AdministrativeReference.Provinces.FirstOrDefault(p => p.Code == code);
        if (province == null) return [raw.ToLower()];

        return new[] { province.Name }
            .Concat(province.Aliases)
            .Concat(province.LegacyNames)
            .Select(t => t.Trim().ToLower())
            .Where(t => t.Length >= 3)
            .Distinct()
            .ToList();
    }

    private sealed class ParameterReplacer(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }

    /// <summary>
    /// Id ứng viên mà công ty của NTD hiện tại được xem liên hệ: đã mở khóa, hoặc đã ứng tuyển vào tin của công ty.
    /// Trả null cho Admin (xem tất cả).
    /// </summary>
    private async Task<HashSet<int>?> GetUnlockedCandidateIdsAsync(List<int> candidateIds, CancellationToken cancellationToken)
    {
        if (_currentUserService.IsAdmin) return null;

        var companyId = await _context.GetCurrentEmployerCompanyIdAsync(_currentUserService, cancellationToken);
        if (companyId == null) return [];

        var unlocked = await _context.CandidateContactUnlocks
            .Where(u => u.CompanyId == companyId && candidateIds.Contains(u.CandidateId))
            .Select(u => u.CandidateId)
            .ToListAsync(cancellationToken);
        var applied = await _context.Applications
            .Where(a => a.Job.CompanyId == companyId && candidateIds.Contains(a.CandidateId))
            .Select(a => a.CandidateId)
            .ToListAsync(cancellationToken);

        return unlocked.Concat(applied).ToHashSet();
    }

    private static int CalculateTotalYears(string? experienceSummary, IEnumerable<(DateTime Start, DateTime? End)> periods)
    {
        int totalMonths = 0;
        foreach (var (start, endOrNull) in periods)
        {
            var end = endOrNull ?? DateTime.Now;
            if (end > start)
            {
                totalMonths += (end.Year - start.Year) * 12 + end.Month - start.Month;
            }
        }
        int totalYears = totalMonths > 0 ? (int)Math.Round((double)totalMonths / 12) : 0;

        // Nếu không có bảng Experiences chi tiết nhưng có trường ExperienceSummary, ước lượng số năm
        if (totalYears == 0 && !string.IsNullOrWhiteSpace(experienceSummary))
        {
            var summary = experienceSummary.ToLower();
            if (summary.Contains("1 năm") || summary.Contains("1 year")) totalYears = 1;
            else if (summary.Contains("2 năm") || summary.Contains("2 years") || summary.Contains("2+")) totalYears = 2;
            else if (summary.Contains("3 năm") || summary.Contains("3 years") || summary.Contains("3+")) totalYears = 3;
            else if (summary.Contains("4 năm") || summary.Contains("4 years")) totalYears = 4;
            else if (summary.Contains("5 năm") || summary.Contains("5 years") || summary.Contains("5+")) totalYears = 5;
            else if (summary.Contains("senior") || summary.Contains("lead")) totalYears = 5;
        }

        return totalYears;
    }

    private static bool MatchesExperience(int totalYears, SearchCandidatesQuery request)
    {
        if (request.MinYearsExp.HasValue && totalYears < request.MinYearsExp.Value) return false;
        if (request.MaxYearsExp.HasValue && totalYears > request.MaxYearsExp.Value) return false;

        if (!string.IsNullOrWhiteSpace(request.Level))
        {
            var level = request.Level.Trim().ToLower();
            if (level.Contains("junior") || level.Contains("fresher")) return totalYears <= 2;
            if (level.Contains("mid")) return totalYears >= 2 && totalYears <= 4;
            if (level.Contains("senior")) return totalYears >= 5 && totalYears <= 8;
            if (level.Contains("lead") || level.Contains("manager")) return totalYears >= 8;
        }

        return true;
    }
}
