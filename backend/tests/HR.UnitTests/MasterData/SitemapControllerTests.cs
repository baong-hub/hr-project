using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using FluentAssertions;
using HR.API.Controllers;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;
using static HR.UnitTests.MasterData.MasterDataTestData;

namespace HR.UnitTests.MasterData;

/// <summary>SitemapController: XML sitemap gồm trang tĩnh + tin / công ty / bài viết công khai.</summary>
public class SitemapControllerTests : IDisposable
{
    private static readonly XNamespace Ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private const string Base = "https://test.vn";

    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    private async Task<(ContentResult Result, XDocument Xml)> Run(IConfiguration? config = null)
    {
        var controller = new SitemapController(_context, config ?? Config(("Frontend:BaseUrl", Base)));
        var result = (await controller.GetSitemap()).Should().BeOfType<ContentResult>().Subject;
        return (result, XDocument.Parse(result.Content!));
    }

    private static List<string> Locs(XDocument xml) =>
        xml.Root!.Elements(Ns + "url").Select(u => u.Element(Ns + "loc")!.Value).ToList();

    private static string? LastMod(XDocument xml, string loc) =>
        xml.Root!.Elements(Ns + "url").Single(u => u.Element(Ns + "loc")!.Value == loc).Element(Ns + "lastmod")?.Value;

    private void AddCompany(int id, bool verified = true, DateTime? deletedAt = null) =>
        _context.Companies.Add(new Company { Id = id, Code = $"C{id}", Name = $"Công ty {id}", IsVerified = verified, DeletedAt = deletedAt });

    private void AddArticle(int id, string slug, bool published = true, DateTime? deletedAt = null, DateTime? publishedAt = null,
        DateTime? updatedAt = null) =>
        _context.Articles.Add(new Article
        {
            Id = id, Title = slug, Slug = slug, Summary = "s", ContentHtml = "<p>x</p>", IsPublished = published,
            DeletedAt = deletedAt, PublishedAt = publishedAt, CreatedAt = new DateTime(2026, 1, 1),
            UpdatedAt = updatedAt ?? new DateTime(2026, 1, 1)
        });

    private static readonly string[] StaticPaths =
        ["/", "/jobs", "/companies", "/blog", "/salary-insights", "/pricing", "/about", "/contact", "/terms", "/privacy"];

    // MD-UT-041
    [Fact]
    public async Task GetSitemap_CoTrangTinhVaUrlDong()
    {
        _context.Jobs.Add(Job(7));
        AddCompany(3);
        AddArticle(1, "cv-dep", publishedAt: DateTime.Now);
        _context.SaveChanges();

        var (result, xml) = await Run();

        result.ContentType.Should().StartWith("application/xml");
        var locs = Locs(xml);
        locs.Should().HaveCount(13);
        locs.Take(10).Should().Equal(StaticPaths.Select(p => Base + p));
        locs.Should().Contain([$"{Base}/jobs/7", $"{Base}/companies/3", $"{Base}/blog/cv-dep"]);
    }

    // MD-UT-042
    [Fact]
    public async Task GetSitemap_LoaiDuLieuKhongCongKhai()
    {
        _context.Jobs.AddRange(
            Job(11, JobStatus.DRAFT),
            Job(12, expiredAt: DateTime.Now.AddDays(-1)),
            Job(13, deletedAt: DateTime.Now));
        AddCompany(21, verified: false);
        AddCompany(22, deletedAt: DateTime.Now);
        AddArticle(31, "bai-nhap", published: false);
        AddArticle(32, "bai-da-xoa", deletedAt: DateTime.Now);
        _context.SaveChanges();

        var locs = Locs((await Run()).Xml);

        locs.Should().HaveCount(10);
        locs.Should().NotContain(l => l.Contains("/jobs/1") || l.Contains("/companies/2") || l.Contains("/blog/bai-"));
    }

    // MD-UT-043
    [Theory]
    [InlineData("Frontend:BaseUrl", "https://a.vn/", "https://a.vn")]
    [InlineData("App:FrontendUrl", "https://b.vn", "https://b.vn")]
    [InlineData(null, null, "https://tuyendung.hamo.vn")]
    public async Task GetSitemap_BaseUrlTheoCauHinh(string? key, string? value, string expectedBase)
    {
        _context.Jobs.Add(Job(7));
        _context.SaveChanges();
        var config = key == null ? Config() : Config((key, value!));

        var locs = Locs((await Run(config)).Xml);

        locs.Should().OnlyContain(l => l.StartsWith(expectedBase + "/"));
        locs.Should().OnlyContain(l => !l.Substring("https://".Length).Contains("//"));
        locs.Should().Contain(expectedBase + "/jobs/7");
    }

    // MD-UT-044
    [Fact]
    public async Task GetSitemap_LastmodLayUpdatedAtHoacCreatedAt()
    {
        var job = Job(7, createdAt: new DateTime(2026, 3, 4, 10, 0, 0));
        job.UpdatedAt = default;
        _context.Jobs.Add(job);
        AddArticle(1, "cv-dep", publishedAt: new DateTime(2026, 5, 6, 8, 0, 0));
        _context.SaveChanges(); // SaveChanges đồng bộ: không tự gán UpdatedAt (chỉ SaveChangesAsync làm)
        _context.Articles.Single().UpdatedAt = default;
        _context.SaveChanges();

        var xml = (await Run()).Xml;

        LastMod(xml, $"{Base}/jobs/7").Should().Be("2026-03-04");
        LastMod(xml, $"{Base}/blog/cv-dep").Should().Be("2026-05-06");
    }

    // MD-UT-045
    [Fact]
    public async Task GetSitemap_GioiHanSoLuongVaThuTuMoiNhat()
    {
        var start = new DateTime(2026, 1, 1);
        for (var i = 1; i <= 1001; i++)
            _context.Jobs.Add(Job(i, createdAt: start.AddMinutes(i))); // tin 1 cũ nhất
        _context.SaveChanges();

        var jobLocs = Locs((await Run()).Xml).Where(l => l.StartsWith(Base + "/jobs/")).ToList();

        jobLocs.Should().HaveCount(1000);
        jobLocs.Should().NotContain($"{Base}/jobs/1");
        jobLocs.First().Should().Be($"{Base}/jobs/1001");
    }
}
