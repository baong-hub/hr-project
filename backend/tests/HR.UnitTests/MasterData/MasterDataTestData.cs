using System;
using HR.Domain.Entities;
using HR.Domain.Enums;

namespace HR.UnitTests.MasterData;

/// <summary>Dữ liệu mẫu dùng riêng cho test module MasterData (meta, sitemap).</summary>
internal static class MasterDataTestData
{
    public static Job Job(int id, JobStatus status = JobStatus.PUBLISHED, DateTime? expiredAt = null,
        string? provinceCode = null, string? categoryCode = null, DateTime? deletedAt = null, DateTime? createdAt = null) =>
        new()
        {
            Id = id,
            CompanyId = 1,
            EmployerId = 1,
            Title = $"Tin {id}",
            Description = "Mô tả tin tuyển dụng",
            Requirements = "Yêu cầu tin tuyển dụng",
            City = "Hà Nội",
            Status = status,
            ExpiredAt = expiredAt ?? DateTime.Now.AddDays(10),
            ProvinceCode = provinceCode,
            CategoryCode = categoryCode,
            DeletedAt = deletedAt,
            CreatedAt = createdAt ?? DateTime.Now,
            UpdatedAt = createdAt ?? DateTime.Now,
        };
}
