using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using HR.Application.Jobs.Common;
using HR.Domain.Entities;
using HR.Domain.Enums;
using Xunit;

namespace HR.UnitTests.Jobs;

/// <summary>
/// Kiểm thử <see cref="JobFilteringHelper"/>: phân tích tham số lọc và áp bộ lọc lên IQueryable (LINQ to Objects).
/// </summary>
public class JobFilteringHelperTests
{
    private const decimal M = 1_000_000m;

    private static Job NewJob(int id, Action<Job>? configure = null)
    {
        var job = new Job { Id = id, Title = $"Job {id}", Description = "Mô tả", Requirements = "Yêu cầu", City = "Hà Nội" };
        configure?.Invoke(job);
        return job;
    }

    private static int[] Ids(IQueryable<Job> query) => query.Select(j => j.Id).OrderBy(id => id).ToArray();

    private static int[] ParseIds(string ids) =>
        ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).OrderBy(i => i).ToArray();

    private static IQueryable<Job> FilterCommon(
        IEnumerable<Job> jobs,
        decimal? salaryFrom = null,
        decimal? salaryTo = null,
        int? postedWithinDays = null,
        bool? isFeatured = null,
        bool? isUrgent = null,
        DateTime? now = null) =>
        JobFilteringHelper.ApplyCommonFilters(
            jobs.AsQueryable(),
            search: null, q: null,
            provinces: null, province: null, city: null,
            categories: null, category: null, industry: null,
            workMode: null, mode: null,
            employmentType: null, type: null,
            experienceLevel: null, level: null,
            salaryFrom: salaryFrom, salaryTo: salaryTo, salary: null,
            postedWithinDays: postedWithinDays, posted: null,
            isFeatured: isFeatured, isUrgent: isUrgent,
            now: now ?? DateTime.Now);

    // ==================== JOB-UT-137 ParsePostedDays ====================

    [Theory]
    [InlineData(3, null, 3)]
    [InlineData(0, "7d", 7)]
    [InlineData(null, "24h", 1)]
    [InlineData(null, "1d", 1)]
    [InlineData(null, "1", 1)]
    [InlineData(null, "3d", 3)]
    [InlineData(null, "week", 7)]
    [InlineData(null, "month", 30)]
    [InlineData(null, "30d", 30)]
    [InlineData(null, "14", 14)]
    [InlineData(null, "abc", null)]
    [InlineData(null, "0", null)]
    [InlineData(null, null, null)]
    public void ParsePostedDays_CacDinhDang_TraSoNgay(int? days, string? posted, int? expected)
    {
        JobFilteringHelper.ParsePostedDays(days, posted).Should().Be(expected);
    }

    // ==================== JOB-UT-138 ApplySalaryBucket ====================

    // 1: 8–10tr, 2: 15–25tr, 3: 40–45tr, 4: 55–70tr, 5: không công bố lương (thoả thuận)
    private static List<Job> SalaryJobs() =>
    [
        NewJob(1, j => { j.SalaryFrom = 8 * M; j.SalaryTo = 10 * M; j.SalaryType = SalaryType.RANGE; }),
        NewJob(2, j => { j.SalaryFrom = 15 * M; j.SalaryTo = 25 * M; j.SalaryType = SalaryType.RANGE; }),
        NewJob(3, j => { j.SalaryFrom = 40 * M; j.SalaryTo = 45 * M; j.SalaryType = SalaryType.RANGE; }),
        NewJob(4, j => { j.SalaryFrom = 55 * M; j.SalaryTo = 70 * M; j.SalaryType = SalaryType.RANGE; }),
        NewJob(5, j => { j.SalaryFrom = null; j.SalaryTo = null; j.SalaryType = SalaryType.NEGOTIABLE; }),
    ];

    [Theory]
    [InlineData("under-10m", "1")]
    [InlineData("duoi-10", "1")]
    [InlineData("10m-20m", "1,2")] // khoảng của tin giao với [10, 20]
    [InlineData("10-15", "1,2")]
    [InlineData("20m-35m", "2")]
    [InlineData("35m-50m", "3")]
    [InlineData("30-50", "3")]
    [InlineData("above-50m", "4")]
    [InlineData("tren-50", "4")]
    [InlineData("negotiable", "5")]
    [InlineData("thoa-thuan", "5")]
    [InlineData("xyz", "1,2,3,4,5")] // key lạ -> không lọc
    public void ApplySalaryBucket_KeyChuanVaAlias_LocDungKhoang(string bucket, string expectedIds)
    {
        var result = JobFilteringHelper.ApplySalaryBucket(SalaryJobs().AsQueryable(), bucket);

        Ids(result).Should().Equal(ParseIds(expectedIds));
    }

    // ==================== JOB-UT-139 ApplyWorkMode ====================

    private static List<Job> WorkModeJobs() =>
    [
        NewJob(1, j => j.WorkMode = WorkMode.ONSITE),
        NewJob(2, j => j.WorkMode = WorkMode.HYBRID),
        NewJob(3, j => j.WorkMode = WorkMode.REMOTE),
    ];

    [Theory]
    [InlineData("on-site", "1")]
    [InlineData("Văn phòng", "1")]
    [InlineData("kết hợp", "2")]
    [InlineData("tu_xa", "3")]
    [InlineData("REMOTE", "3")]
    [InlineData("xyz", "1,2,3")]
    [InlineData(null, "1,2,3")]
    public void ApplyWorkMode_TiengVietVaMaChuan_LocDung(string? value, string expectedIds)
    {
        var result = JobFilteringHelper.ApplyWorkMode(WorkModeJobs().AsQueryable(), value);

        Ids(result).Should().Equal(ParseIds(expectedIds));
    }

    // ==================== JOB-UT-140 ApplyEmploymentType ====================

    private static List<Job> EmploymentJobs() =>
    [
        NewJob(1, j => j.EmploymentType = "Full-time"),
        NewJob(2, j => j.EmploymentType = "Part-time"),
        NewJob(3, j => j.EmploymentType = "Hợp đồng"),
        NewJob(4, j => j.EmploymentType = "Thực tập"),
        NewJob(5, j => j.EmploymentType = "Freelance"),
        NewJob(6, j => j.EmploymentType = "Toàn thời gian"),
    ];

    [Theory]
    [InlineData("fulltime", "1,6")]
    [InlineData("Toàn thời gian", "1,6")]
    [InlineData("part-time", "2")]
    [InlineData("hợp đồng", "3")]
    [InlineData("thực tập", "4")]
    [InlineData("freelance", "5")] // giá trị lạ -> Contains
    public void ApplyEmploymentType_CacBiDanh_LocDung(string value, string expectedIds)
    {
        var result = JobFilteringHelper.ApplyEmploymentType(EmploymentJobs().AsQueryable(), value);

        Ids(result).Should().Equal(ParseIds(expectedIds));
    }

    // ==================== JOB-UT-141 ApplyExperienceLevel ====================

    private static List<Job> ExperienceJobs() =>
    [
        NewJob(1, j => j.ExperienceLevel = "Thực tập sinh"),
        NewJob(2, j => j.ExperienceLevel = "Fresher"),
        NewJob(3, j => j.ExperienceYearsMin = 1),
        NewJob(4, j => j.ExperienceYearsMin = 2),
        NewJob(5, j => j.ExperienceYearsMin = 3),
        NewJob(6, j => j.ExperienceLevel = "3-5 năm"),
        NewJob(7, j => j.ExperienceLevel = "Senior"),
        NewJob(8, j => j.ExperienceYearsMin = 6),
        NewJob(9, j => j.ExperienceLevel = "5+ năm"),
        NewJob(10, j => j.Title = "Tech Lead .NET"),
        NewJob(11, j => j.Title = "Giám đốc kinh doanh"),
        NewJob(12, j => j.ExperienceYearsMin = 4),
    ];

    [Theory]
    [InlineData("intern", "1")]
    [InlineData("fresher", "2")]
    [InlineData("junior", "3,4")]
    [InlineData("middle", "5,6,12")]
    [InlineData("senior", "7,8,9")] // KHÔNG khớp tin "3-5 năm"
    [InlineData("lead", "10")]
    [InlineData("manager", "11")]
    public void ApplyExperienceLevel_CacMuc_LocDung(string value, string expectedIds)
    {
        var result = JobFilteringHelper.ApplyExperienceLevel(ExperienceJobs().AsQueryable(), value);

        Ids(result).Should().Equal(ParseIds(expectedIds));
    }

    // ==================== JOB-UT-142 / 143 Resolve codes ====================

    [Fact]
    public void ResolveProvinceCodes_TenTinhVaMaCu_QuyVeMaChuan()
    {
        var codes = JobFilteringHelper.ResolveProvinceCodes("ha-noi,HCM", null, "Đà Nẵng");

        codes.Should().Contain(["ha-noi", "HN", "ho-chi-minh", "HCM", "da-nang", "DN"]);
        codes.Select(c => c.ToLowerInvariant()).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void ResolveCategoryCodes_TenNganhVaMaCu_QuyVeMaChuan()
    {
        var codes = JobFilteringHelper.ResolveCategoryCodes("IT", null, "Kế toán - Kiểm toán");

        codes.Should().Contain(["cong-nghe-thong-tin", "IT", "SOFTWARE", "ke-toan-kiem-toan", "ACCOUNTING"]);
        codes.Select(c => c.ToLowerInvariant()).Should().OnlyHaveUniqueItems();
    }

    // ==================== JOB-UT-144..146 ApplyCommonFilters ====================

    [Fact]
    public void ApplyCommonFilters_KhoangLuongTuDen_GiaoNhauVoiKhoangCuaTin()
    {
        var jobs = new List<Job>
        {
            NewJob(1, j => { j.SalaryFrom = 8 * M; j.SalaryTo = 10 * M; }),   // dưới khoảng
            NewJob(2, j => { j.SalaryFrom = 15 * M; j.SalaryTo = 25 * M; }),  // giao
            NewJob(3, j => { j.SalaryFrom = 40 * M; j.SalaryTo = 45 * M; }),  // trên khoảng
            NewJob(4, j => { j.SalaryFrom = null; j.SalaryTo = null; }),      // không công bố
            NewJob(5, j => { j.SalaryFrom = null; j.SalaryTo = 22 * M; }),    // không công bố đầu dưới
            NewJob(6, j => { j.SalaryFrom = 35 * M; j.SalaryTo = null; }),    // đầu dưới vượt 30
            NewJob(7, j => { j.SalaryFrom = 10 * M; j.SalaryTo = null; }),    // không công bố đầu trên
        };

        var result = FilterCommon(jobs, salaryFrom: 20 * M, salaryTo: 30 * M);

        Ids(result).Should().Equal(2, 4, 5, 7);
    }

    [Theory]
    [InlineData(true, null, "1,2")]
    [InlineData(null, true, "1,3")]
    [InlineData(true, true, "1")]
    [InlineData(false, false, "1,2,3,4,5")]
    [InlineData(null, null, "1,2,3,4,5")]
    public void ApplyCommonFilters_NoiBatVaKhan_ChiTinConHieuLuc(bool? isFeatured, bool? isUrgent, string expectedIds)
    {
        var now = DateTime.Now;
        var jobs = new List<Job>
        {
            NewJob(1, j => { j.IsFeatured = true; j.FeaturedUntil = null; j.IsUrgent = true; j.UrgentUntil = null; }),
            NewJob(2, j => { j.IsFeatured = true; j.FeaturedUntil = now.AddDays(3); }),
            NewJob(3, j => { j.IsUrgent = true; j.UrgentUntil = now.AddDays(1); j.IsFeatured = true; j.FeaturedUntil = now.AddDays(-1); }),
            NewJob(4, j => { j.IsFeatured = true; j.FeaturedUntil = now.AddDays(-2); j.IsUrgent = true; j.UrgentUntil = now.AddMinutes(-1); }),
            NewJob(5),
        };

        var result = FilterCommon(jobs, isFeatured: isFeatured, isUrgent: isUrgent, now: now);

        Ids(result).Should().Equal(ParseIds(expectedIds));
    }

    [Fact]
    public void ApplyCommonFilters_DangTrongSoNgay_LocTheoCreatedAt()
    {
        var now = DateTime.Now;
        var jobs = new List<Job>
        {
            NewJob(1, j => j.CreatedAt = now.AddDays(-1)),
            NewJob(2, j => j.CreatedAt = now.AddDays(-3).AddMinutes(1)),
            NewJob(3, j => j.CreatedAt = now.AddDays(-3).AddMinutes(-1)),
            NewJob(4, j => j.CreatedAt = now.AddDays(-10)),
        };

        var result = FilterCommon(jobs, postedWithinDays: 3, now: now);

        Ids(result).Should().Equal(1, 2);
    }
}
