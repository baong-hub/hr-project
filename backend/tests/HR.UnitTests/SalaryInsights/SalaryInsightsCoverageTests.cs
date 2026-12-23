using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.SalaryInsights.Dtos;
using HR.Application.SalaryInsights.Queries;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.UnitTests.SalaryInsights;

/// <summary>
/// Kiểm thử báo cáo lương: chọn mẫu (trạng thái, 12 tháng, có lương), quy đổi triệu VNĐ, phân vị,
/// nhóm theo kinh nghiệm / ngành / kỹ năng và bộ lọc ngành / tỉnh.
/// </summary>
public class SalaryInsightsCoverageTests : IDisposable
{
    private const decimal M = 1_000_000m;
    private readonly ApplicationDbContext _context;
    private int _nextId = 1;

    public SalaryInsightsCoverageTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _context.Companies.Add(new Company { Id = 1, Code = "C1", Name = "Tech Corp", IsVerified = true });
        _context.SaveChanges();
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private Job AddJob(decimal? from, decimal? to, Action<Job>? configure = null)
    {
        var job = new Job
        {
            Id = _nextId++,
            CompanyId = 1,
            EmployerId = 1,
            Title = "Nhân viên",
            Category = "Công nghệ thông tin",
            City = "Hà Nội",
            Requirements = "",
            Status = JobStatus.PUBLISHED,
            SalaryFrom = from,
            SalaryTo = to,
            ExpiredAt = DateTime.Today.AddDays(30),
            CreatedAt = DateTime.Now.AddDays(-10)
        };
        configure?.Invoke(job);
        _context.Jobs.Add(job);
        _context.SaveChanges();
        return job;
    }

    private Task<SalaryInsightsResultDto> Run(string? category = null, string? location = null) =>
        new GetSalaryInsightsHandler(_context).Handle(new GetSalaryInsightsQuery(category, location), CancellationToken.None);

    [Fact]
    public async Task Handle_KhongCoDuLieu_TraSo0VaDanhSachRong()
    {
        var result = await Run();

        result.QueryCategory.Should().Be("Tất cả ngành nghề");
        result.QueryLocation.Should().Be("Toàn quốc");
        result.TotalJobsAnalyzed.Should().Be(0);
        result.OverallAverageMillionVnd.Should().Be(0);
        result.OverallMedianMillionVnd.Should().Be(0);
        result.OverallP25MillionVnd.Should().Be(0);
        result.OverallP75MillionVnd.Should().Be(0);
        result.ByExperienceLevel.Should().BeEmpty();
        result.ByCategory.Should().BeEmpty();
        result.TopPayingSkills.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_BaTinCoLuong_TinhTrungBinhVaPhanVi()
    {
        AddJob(10 * M, 20 * M); // giữa 15
        AddJob(20 * M, 30 * M); // 25
        AddJob(30 * M, 50 * M); // 40

        var result = await Run();

        result.TotalJobsAnalyzed.Should().Be(3);
        result.OverallAverageMillionVnd.Should().Be(26.7m); // 80 / 3 làm tròn 1 chữ số
        result.OverallMedianMillionVnd.Should().Be(25);
        result.OverallP25MillionVnd.Should().Be(15);
        result.OverallP75MillionVnd.Should().Be(25);
    }

    [Theory]
    [InlineData(JobStatus.PUBLISHED, true)]
    [InlineData(JobStatus.EXPIRED, true)]
    [InlineData(JobStatus.CLOSED, true)]
    [InlineData(JobStatus.PAUSED, true)]
    [InlineData(JobStatus.DRAFT, false)]
    [InlineData(JobStatus.PENDING_REVIEW, false)]
    [InlineData(JobStatus.REJECTED, false)]
    public async Task Handle_TrangThaiTin_ChiTinDaCongBoLaDuLieuThiTruong(JobStatus status, bool counted)
    {
        AddJob(10 * M, 20 * M, j => j.Status = status);

        var result = await Run();

        result.TotalJobsAnalyzed.Should().Be(counted ? 1 : 0);
    }

    [Fact]
    public async Task Handle_TinCuHon12ThangHoacDaXoaHoacKhongCoLuong_BiLoai()
    {
        AddJob(10 * M, 20 * M, j => j.CreatedAt = DateTime.Now.AddMonths(-13));
        AddJob(10 * M, 20 * M, j => j.DeletedAt = DateTime.Now);
        AddJob(null, null);
        AddJob(10 * M, 20 * M, j => j.CreatedAt = DateTime.Now.AddMonths(-11)); // còn trong 12 tháng

        var result = await Run();

        result.TotalJobsAnalyzed.Should().Be(1);
        result.OverallMedianMillionVnd.Should().Be(15);
    }

    [Theory]
    [InlineData(18e6, null, 18d)]       // chỉ có lương từ
    [InlineData(null, 22e6, 22d)]       // chỉ có lương đến
    [InlineData(12d, 18d, 15d)]                 // dữ liệu đã nhập theo đơn vị triệu
    [InlineData(12.5e6, 13e6, 12.8)] // làm tròn 1 chữ số
    [InlineData(3e6, null, 3d)]         // biên dưới
    [InlineData(300e6, null, 300d)]     // biên trên
    public async Task Handle_QuyDoiLuong_RaTrieuVnd(double? from, double? to, double expected)
    {
        AddJob((decimal?)from, (decimal?)to);

        var result = await Run();

        result.TotalJobsAnalyzed.Should().Be(1);
        result.OverallMedianMillionVnd.Should().Be((decimal)expected);
    }

    [Theory]
    [InlineData(2e6, null)]   // < 3 triệu: bất thường
    [InlineData(500e6, null)] // > 300 triệu: bất thường
    [InlineData(500e3, 900e3)]  // lương < 1 triệu, không quy đổi được
    [InlineData(0d, 0d)]
    public async Task Handle_LuongBatThuong_BiLoaiKhoiMau(double? from, double? to)
    {
        AddJob((decimal?)from, (decimal?)to);

        var result = await Run();

        result.TotalJobsAnalyzed.Should().Be(0);
    }

    [Theory]
    [InlineData(0, "", "Intern / Fresher (< 1 năm)")]
    [InlineData(null, "Intern", "Intern / Fresher (< 1 năm)")]
    [InlineData(null, "Fresher", "Intern / Fresher (< 1 năm)")]
    [InlineData(null, "Thực tập sinh", "Intern / Fresher (< 1 năm)")]
    [InlineData(null, "Không yêu cầu kinh nghiệm", "Intern / Fresher (< 1 năm)")]
    [InlineData(null, "Dưới 1 năm", "Intern / Fresher (< 1 năm)")]
    [InlineData(null, "Junior", "Junior (1 - 2 năm)")]
    [InlineData(null, "2 năm kinh nghiệm", "Junior (1 - 2 năm)")]
    [InlineData(null, "Middle", "Middle (3 - 4 năm)")]
    [InlineData(null, "Mid-level", "Middle (3 - 4 năm)")]
    [InlineData(4, "Junior", "Middle (3 - 4 năm)")]    // trường số được ưu tiên hơn mô tả
    [InlineData(null, "Senior", "Senior (5 - 7 năm)")]
    [InlineData(null, "Trên 5 năm", "Senior (5 - 7 năm)")]
    [InlineData(null, "Team Lead", "Lead / Manager (> 7 năm)")]
    [InlineData(null, "Manager", "Lead / Manager (> 7 năm)")]
    [InlineData(null, "Trưởng phòng", "Lead / Manager (> 7 năm)")]
    [InlineData(null, "Giám đốc", "Lead / Manager (> 7 năm)")]
    [InlineData(10, "", "Lead / Manager (> 7 năm)")]
    public async Task Handle_NhomKinhNghiem_SuyRaDungNhom(int? yearsMin, string level, string expectedBucket)
    {
        AddJob(20 * M, 30 * M, j => { j.ExperienceYearsMin = yearsMin; j.ExperienceLevel = level; });

        var result = await Run();

        var bucket = result.ByExperienceLevel.Should().ContainSingle().Subject;
        bucket.Title.Should().Be(expectedBucket);
        bucket.SampleCount.Should().Be(1);
        bucket.MedianSalaryMillionVnd.Should().Be(25);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Không rõ")]   // không có số, không có từ khoá
    [InlineData("150 năm")]    // ngoài mọi nhóm
    public async Task Handle_KhongXacDinhDuocKinhNghiem_KhongVaoNhomNao(string level)
    {
        AddJob(20 * M, 30 * M, j => j.ExperienceLevel = level);

        var result = await Run();

        result.TotalJobsAnalyzed.Should().Be(1);      // vẫn tính vào tổng thể
        result.ByExperienceLevel.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_NhomKinhNghiem_TinhMinMaxVaPhanVi()
    {
        AddJob(10 * M, 10 * M, j => j.ExperienceLevel = "Junior");
        AddJob(20 * M, 20 * M, j => j.ExperienceLevel = "Junior");
        AddJob(30 * M, 30 * M, j => j.ExperienceLevel = "Junior");
        AddJob(40 * M, 40 * M, j => j.ExperienceLevel = "Junior");
        AddJob(60 * M, 60 * M, j => j.ExperienceLevel = "Senior");

        var result = await Run();

        result.ByExperienceLevel.Select(b => b.Title).Should().Equal("Junior (1 - 2 năm)", "Senior (5 - 7 năm)"); // theo thứ tự nhóm
        result.ByExperienceLevel[0].Should().Be(new SalaryBenchmarkDto("Junior (1 - 2 năm)", 10, 40, 20, 10, 30, 4));
    }

    [Fact]
    public async Task Handle_NhomTheoNganh_SapXepTheoSoMauRoiTrungViVaGanKhac()
    {
        AddJob(10 * M, 10 * M, j => j.Category = "Kế toán");
        AddJob(12 * M, 12 * M, j => j.Category = "Kế toán");
        AddJob(50 * M, 50 * M, j => j.Category = "Công nghệ thông tin");
        AddJob(20 * M, 20 * M, j => j.Category = "");
        AddJob(30 * M, 30 * M, j => j.Category = "Marketing");

        var result = await Run();

        result.ByCategory.Select(c => c.Category).Should().Equal("Kế toán", "Công nghệ thông tin", "Marketing", "Khác");
        result.ByCategory[0].Should().Be(new CategorySalaryDto("Kế toán", 10, 10, 12, 2));
    }

    [Fact]
    public async Task Handle_NhomTheoNganh_ToiDa6Nganh()
    {
        for (var i = 1; i <= 8; i++)
        {
            var category = $"Ngành {i}";
            AddJob(i * 10 * M, i * 10 * M, j => j.Category = category);
        }

        var result = await Run();

        result.ByCategory.Should().HaveCount(6);
        result.ByCategory.First().Category.Should().Be("Ngành 8"); // cùng số mẫu -> trung vị cao hơn lên trước
    }

    [Fact]
    public async Task Handle_KyNang_TimTheoTieuDeVaYeuCauSapXepTheoTrungVi()
    {
        AddJob(40 * M, 40 * M, j => { j.Title = "Backend Engineer"; j.Requirements = "Thành thạo C#, SQL Server"; });
        AddJob(20 * M, 20 * M, j => { j.Title = "Frontend Developer"; j.Requirements = "ReactJS, TypeScript"; });
        AddJob(30 * M, 30 * M, j => { j.Title = "Kế toán viên"; j.Requirements = "Cẩn thận"; }); // không khớp kỹ năng nào

        var result = await Run();

        result.TopPayingSkills.Should().Equal(
            new SkillSalaryDto(".NET / C#", 40, 1),
            new SkillSalaryDto("Data / SQL", 40, 1),
            new SkillSalaryDto("React / Frontend", 20, 1));
    }

    [Fact]
    public async Task Handle_KyNangAiCanTachTu_KhongKhopChuoiCon()
    {
        // " ai " phải là từ riêng: "maintain" không được tính là AI
        AddJob(50 * M, 50 * M, j => { j.Title = "Kỹ sư"; j.Requirements = "maintain hệ thống"; });
        AddJob(60 * M, 60 * M, j => { j.Title = "Kỹ sư AI"; j.Requirements = "PyTorch"; });

        var result = await Run();

        result.TopPayingSkills.Should().ContainSingle().Which.Should().Be(new SkillSalaryDto("AI / Machine Learning", 60, 1));
    }

    [Fact]
    public async Task Handle_KyNang_ToiDa8KyNang()
    {
        AddJob(30 * M, 30 * M, j =>
        {
            j.Title = "Fullstack";
            j.Requirements = "machine learning, docker, react, c#, spring, python, nodejs, golang, flutter, sql, seo, sales";
        });

        var result = await Run();

        result.TopPayingSkills.Should().HaveCount(8);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("all", "ALL")]
    [InlineData("Tất cả", "toàn quốc")]
    [InlineData("  ", "")]
    public async Task Handle_BoLocTatCa_KhongLoc(string? category, string? location)
    {
        AddJob(10 * M, 20 * M, j => { j.CategoryCode = "cong-nghe-thong-tin"; j.ProvinceCode = "ha-noi"; });
        AddJob(10 * M, 20 * M, j => { j.CategoryCode = "kinh-doanh-ban-hang"; j.ProvinceCode = "ho-chi-minh"; });

        var result = await Run(category, location);

        result.TotalJobsAnalyzed.Should().Be(2);
        result.QueryCategory.Should().Be("Tất cả ngành nghề");
        result.QueryLocation.Should().Be("Toàn quốc");
    }

    [Fact]
    public async Task Handle_LocTheoNganhVaTinh_NhanCaMaCu()
    {
        AddJob(10 * M, 20 * M, j => { j.CategoryCode = "IT"; j.ProvinceCode = "HN"; });                          // mã cũ
        AddJob(20 * M, 30 * M, j => { j.CategoryCode = "cong-nghe-thong-tin"; j.ProvinceCode = "ha-noi"; });
        AddJob(30 * M, 40 * M, j => { j.CategoryCode = "cong-nghe-thong-tin"; j.ProvinceCode = "ho-chi-minh"; j.City = "Hồ Chí Minh"; }); // khác tỉnh
        AddJob(40 * M, 50 * M, j => { j.CategoryCode = "kinh-doanh-ban-hang"; j.Category = "Kinh doanh"; j.ProvinceCode = "ha-noi"; }); // khác ngành

        var result = await Run(" cong-nghe-thong-tin ", "ha-noi");

        result.QueryCategory.Should().Be("cong-nghe-thong-tin");
        result.QueryLocation.Should().Be("ha-noi");
        result.TotalJobsAnalyzed.Should().Be(2);
        result.OverallMedianMillionVnd.Should().Be(15);
    }

    // RPT-UT-063 [BUG-RPT-03]
    [Fact]
    public async Task Handle_KyNangJavaScript_KhongTinhVaoJava()
    {
        AddJob(30 * M, 30 * M, j => { j.Title = "ReactJS / JavaScript Developer"; j.Requirements = "JavaScript, HTML, CSS"; });

        var result = await Run();

        result.TopPayingSkills.Select(s => s.Skill).Should().Contain("React / Frontend").And.NotContain("Java / Spring");
    }

    // RPT-UT-064
    [Fact]
    public async Task Handle_KyNangJavaDungRieng_VanTinhVaoJava()
    {
        AddJob(35 * M, 35 * M, j => { j.Title = "Java Developer (Spring Boot)"; j.Requirements = "Java 17"; });

        var result = await Run();

        result.TopPayingSkills.Should().ContainSingle(s => s.Skill == "Java / Spring")
            .Which.JobCount.Should().Be(1);
    }
}
