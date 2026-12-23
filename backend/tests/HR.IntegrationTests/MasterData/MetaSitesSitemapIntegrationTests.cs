using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using FluentAssertions;
using HR.Application.Common.Models;
using HR.Application.Sites.Queries.GetSites;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.MasterData;

/// <summary>/api/v1/meta/*, /api/v1/sites và sitemap.xml (module MasterData).</summary>
[Collection(IntegrationTestCollection.Name)]
public class MetaSitesSitemapIntegrationTests : IAsyncLifetime
{
    private const int AdminId = 760;
    private const int EmployerUserId = 761;
    private const int EmployerId = 761;
    private const int CompanyId = 100;
    private const int UserViewerId = 762;
    private const string UserViewOnlyRole = "ITMD Chỉ xem người dùng";

    private static readonly XNamespace SitemapNs = "http://www.sitemaps.org/schemas/sitemap/0.9";

    private readonly HrApiFactory _factory;

    public MetaSitesSitemapIntegrationTests(HrApiFactory factory) => _factory = factory;

    public sealed record ProvinceItem(string Code, string Name, string Type, int JobCount);
    public sealed record IndustryItem(string Code, string Name, int JobCount);

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, AdminId, "admin760@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateCompanyAsync(db, CompanyId, "Công ty Meta");
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, EmployerId, CompanyId);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task SeedJobsAsync(params Job[] jobs) => _factory.WithDbAsync(async db =>
    {
        db.Jobs.AddRange(jobs);
        await db.SaveChangesAsync();
    });

    private static Job NewJob(int id, JobStatus status = JobStatus.PUBLISHED, DateTime? expiredAt = null,
        string? province = null, string? category = null)
    {
        var job = TestDatabaseHelper.NewJob(id, CompanyId, EmployerId, $"Tin {id}", status, expiredAt);
        job.ProvinceCode = province;
        job.CategoryCode = category;
        return job;
    }

    /// <summary>/meta/* có [ResponseCache(60)] + UseResponseCaching: gửi no-cache để không nhận bản lưu từ test khác.</summary>
    private async Task<List<T>> GetMetaAsync<T>(string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("Cache-Control", "no-cache");
        request.Headers.TryAddWithoutValidation("Pragma", "no-cache");
        var response = await _factory.CreateAnonymousClient().SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ApiResponse<List<T>>>())!.Data!;
    }

    // MD-IT-023
    [Fact]
    public async Task GetProvinces_Khach_DemTinCongKhaiGopMaCu()
    {
        await SeedJobsAsync(
            NewJob(1, province: "HN"),
            NewJob(2, province: "ha-noi"),
            NewJob(3, JobStatus.DRAFT, province: "ha-noi"));

        var items = await GetMetaAsync<ProvinceItem>("/api/v1/meta/provinces");

        items.Should().HaveCount(34);
        items.Single(i => i.Code == "ha-noi").JobCount.Should().Be(2);
    }

    // MD-IT-024
    [Fact]
    public async Task GetProvinces_KhongCoTin_MoiTinhBang0()
    {
        var items = await GetMetaAsync<ProvinceItem>("/api/v1/meta/provinces");

        items.Should().HaveCount(34);
        items.Should().OnlyContain(i => i.JobCount == 0);
    }

    // MD-IT-025
    [Fact]
    public async Task GetIndustries_Khach_DemTinCongKhaiGopMaCu()
    {
        await SeedJobsAsync(
            NewJob(1, category: "IT"),
            NewJob(2, category: "cong-nghe-thong-tin"),
            NewJob(3, expiredAt: DateTime.Today.AddDays(-2), category: "IT"));

        var items = await GetMetaAsync<IndustryItem>("/api/v1/meta/industries");

        items.Should().HaveCount(36);
        items.Single(i => i.Code == "cong-nghe-thong-tin").JobCount.Should().Be(2);
    }

    // MD-IT-027
    [Fact]
    public async Task GetSites_ChiChiNhanhDangHoatDong()
    {
        await _factory.WithDbAsync(async db =>
        {
            db.Sites.AddRange(
                new Site { Id = 3, Code = "S3", Name = "Ngưng", CompanyId = TestDatabaseHelper.DefaultCompanyId, IsActive = false },
                new Site { Id = 2, Code = "S2", Name = "Chi nhánh 2", CompanyId = TestDatabaseHelper.DefaultCompanyId, IsActive = true });
            await db.SaveChangesAsync();
        });

        var response = await (await _factory.CreateClientForUserAsync(AdminId)).GetAsync("/api/v1/sites");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var sites = (await response.Content.ReadFromJsonAsync<ApiResponse<List<SiteDto>>>())!.Data!;
        sites.Select(s => s.Id).Should().Equal(TestDatabaseHelper.DefaultSiteId, 2);
        sites.Should().OnlyContain(s => s.CompanyName == "HR Platform");
    }

    // MD-IT-028
    [Fact]
    public async Task GetSites_NguoiChiCoQuyenUserView_DuocPhep()
    {
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.EnsureRoleWithPermissionsAsync(db, UserViewOnlyRole, 2, "user:view");
            await TestDatabaseHelper.CreateUserAsync(db, UserViewerId, "viewer762@example.com", UserViewOnlyRole);
        });

        var response = await (await _factory.CreateClientForUserAsync(UserViewerId)).GetAsync("/api/v1/sites");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // MD-IT-029
    [Fact]
    public async Task GetSitemap_Khach_XmlHopLeChiCoTinCongKhai()
    {
        await SeedJobsAsync(NewJob(1), NewJob(2, JobStatus.DRAFT));

        var response = await _factory.CreateAnonymousClient().GetAsync("/sitemap.xml");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/xml");
        response.Content.Headers.ContentType.CharSet.Should().BeEquivalentTo("utf-8");
        var xml = XDocument.Parse(await response.Content.ReadAsStringAsync());
        var locs = xml.Root!.Elements(SitemapNs + "url").Select(u => u.Element(SitemapNs + "loc")!.Value).ToList();
        locs.Should().Contain(l => l.EndsWith("/jobs/1"));
        locs.Should().NotContain(l => l.EndsWith("/jobs/2"));
    }

    // MD-IT-030
    [Fact]
    public async Task GetSitemap_HaiRouteTraCungNoiDung()
    {
        await SeedJobsAsync(NewJob(1));
        var client = _factory.CreateAnonymousClient();

        var root = await client.GetAsync("/sitemap.xml");
        var api = await client.GetAsync("/api/v1/sitemap.xml");

        root.StatusCode.Should().Be(HttpStatusCode.OK);
        api.StatusCode.Should().Be(HttpStatusCode.OK);
        (await api.Content.ReadAsStringAsync()).Should().Be(await root.Content.ReadAsStringAsync());
    }
}
