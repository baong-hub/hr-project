using System;
using System.Collections.Generic;
using System.Linq;
using HR.Domain.Reference;

namespace HR.Application.Companies.Queries.GetCompanies;

/// <summary>
/// Xác định ngành nghề / tỉnh thành của doanh nghiệp từ dữ liệu nhập tự do (VD "Tài chính - Ngân hàng",
/// "Quận 7, TP. HCM") để khớp với bộ lọc theo mã chuẩn của /meta (ngan-hang-tai-chinh, ho-chi-minh).
/// So khớp theo cụm từ nguyên vẹn (không dấu, không phân biệt hoa thường); cụm nằm trong cụm dài hơn
/// của mã khác thì bỏ (VD "điện tử" trong "thương mại điện tử" không tính là ngành Điện tử).
/// </summary>
public static class CompanyFilterMatcher
{
    // Mã ngành cũ (dữ liệu mẫu) -> mã chuẩn, chỉ dùng khi tên ngành không nhận diện được
    private static readonly Dictionary<string, string> LegacyIndustryCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["IT"] = "cong-nghe-thong-tin",
        ["FINANCE"] = "ngan-hang-tai-chinh",
        ["SALES"] = "kinh-doanh-ban-hang",
        ["MARKETING"] = "marketing-truyen-thong",
        ["LOGISTICS"] = "van-tai-kho-van-logistics",
        ["MANUFACTURING"] = "san-xuat-van-hanh",
        ["HEALTHCARE"] = "y-te-duoc",
        ["EDUCATION"] = "giao-duc-dao-tao",
        ["CONSTRUCTION"] = "xay-dung-kien-truc",
        ["HOSPITALITY"] = "nha-hang-khach-san",
        ["HR"] = "nhan-su-tuyen-dung",
        ["DESIGN"] = "thiet-ke-sang-tao",
    };

    // Mã tỉnh viết tắt cũ -> mã chuẩn
    private static readonly Dictionary<string, string> LegacyProvinceCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HN"] = "ha-noi",
        ["HCM"] = "ho-chi-minh",
        ["DN"] = "da-nang",
        ["HP"] = "hai-phong",
        ["CT"] = "can-tho",
        ["TTH"] = "hue",
        ["BN"] = "bac-ninh",
    };

    private static readonly Lazy<List<(string Code, string Phrase)>> CategoryPhrases = new(() =>
        AdministrativeReference.Categories
            .SelectMany(c => c.Name.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => (c.Code, Phrase: AdministrativeReference.Normalize(part))))
            .Where(x => x.Phrase.Length >= 4 && x.Code != "khac")
            .Distinct()
            .ToList());

    private static readonly Lazy<List<(string Code, string Phrase)>> ProvincePhrases = new(() =>
        AdministrativeReference.Provinces
            .SelectMany(p => new[] { p.Name }.Concat(p.Aliases).Concat(p.LegacyNames)
                .Select(text => (p.Code, Phrase: AdministrativeReference.Normalize(text))))
            // Bỏ viết tắt 2 ký tự (hn, dn...) vì dễ trùng một từ bất kỳ; giữ "hcm", "tth"
            .Where(x => x.Phrase.Length >= 3)
            .Distinct()
            .ToList());

    /// <summary>Chuẩn hóa giá trị bộ lọc ngành (mã hoặc tên) về mã chuẩn; null nếu không nhận diện được.</summary>
    public static string? ResolveCategoryCode(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var raw = input.Trim();
        var byCode = AdministrativeReference.Categories.FirstOrDefault(c => string.Equals(c.Code, raw, StringComparison.OrdinalIgnoreCase));
        if (byCode != null) return byCode.Code;
        var norm = AdministrativeReference.Normalize(raw);
        if (norm is "khac" or "other") return "khac";
        return AdministrativeReference.Categories.FirstOrDefault(c => AdministrativeReference.Normalize(c.Name) == norm)?.Code
            ?? (LegacyIndustryCodes.TryGetValue(raw, out var legacy) ? legacy : null);
    }

    /// <summary>Chuẩn hóa giá trị bộ lọc tỉnh (mã, tên hoặc tên gọi khác) về mã chuẩn.</summary>
    public static string? ResolveProvinceCode(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var raw = input.Trim();
        return LegacyProvinceCodes.TryGetValue(raw, out var legacy) ? legacy : AdministrativeReference.MatchProvince(raw);
    }

    /// <summary>Các mã ngành chuẩn mà doanh nghiệp thuộc về (rỗng = "Khác").</summary>
    public static HashSet<string> CategoriesOf(string? industry, string? industryCode)
    {
        var result = MatchPhrases(industry, CategoryPhrases.Value);

        if (!string.IsNullOrWhiteSpace(industryCode))
        {
            var code = industryCode.Trim();
            if (AdministrativeReference.Categories.Any(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase)))
                result.Add(code.ToLowerInvariant());
            else if (result.Count == 0 && LegacyIndustryCodes.TryGetValue(code, out var mapped))
                result.Add(mapped);
        }

        result.Remove("khac");
        return result;
    }

    /// <summary>Doanh nghiệp có thuộc ngành (mã chuẩn) không.</summary>
    public static bool MatchesCategory(string categoryCode, string? industry, string? industryCode)
    {
        var categories = CategoriesOf(industry, industryCode);
        return categoryCode == "khac" ? categories.Count == 0 : categories.Contains(categoryCode);
    }

    /// <summary>Doanh nghiệp có trụ sở / văn phòng tại tỉnh (mã chuẩn) không.</summary>
    public static bool MatchesProvince(string provinceCode, string? storedProvinceCode, params string?[] addresses)
    {
        if (!string.IsNullOrWhiteSpace(storedProvinceCode))
        {
            var stored = storedProvinceCode.Trim();
            if (string.Equals(stored, provinceCode, StringComparison.OrdinalIgnoreCase)) return true;
            if (LegacyProvinceCodes.TryGetValue(stored, out var mapped) && mapped == provinceCode) return true;
        }

        return addresses.Any(a => MatchPhrases(a, ProvincePhrases.Value).Contains(provinceCode));
    }

    /// <summary>
    /// Tìm các mã có cụm từ xuất hiện nguyên vẹn trong văn bản; bỏ lần xuất hiện nằm trọn trong cụm dài hơn của mã khác.
    /// </summary>
    private static HashSet<string> MatchPhrases(string? text, List<(string Code, string Phrase)> phrases)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var norm = AdministrativeReference.Normalize(text);
        if (norm.Length == 0) return result;

        var padded = $" {norm} ";
        var hits = new List<(string Code, int Start, int End)>();
        foreach (var (code, phrase) in phrases)
        {
            var needle = $" {phrase} ";
            var idx = padded.IndexOf(needle, StringComparison.Ordinal);
            while (idx >= 0)
            {
                hits.Add((code, idx, idx + needle.Length));
                idx = padded.IndexOf(needle, idx + 1, StringComparison.Ordinal);
            }
        }

        foreach (var hit in hits)
        {
            var covered = hits.Any(o => o.Code != hit.Code
                && o.Start <= hit.Start && o.End >= hit.End
                && (o.End - o.Start) > (hit.End - hit.Start));
            if (!covered) result.Add(hit.Code);
        }

        return result;
    }
}
