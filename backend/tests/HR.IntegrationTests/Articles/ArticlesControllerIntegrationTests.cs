using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Articles.Dtos;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.IntegrationTests.Common;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.IntegrationTests.Articles;

[Collection(IntegrationTestCollection.Name)]
public class ArticlesControllerIntegrationTests : IAsyncLifetime
{
    private const int AdminId = 850;
    private const int EmployerUserId = 851;
    private const int CandidateId = 852;

    private readonly HrApiFactory _factory;

    public ArticlesControllerIntegrationTests(HrApiFactory factory) => _factory = factory;

    public async Task InitializeAsync()
    {
        await _factory.ResetDatabaseAsync();
        await _factory.WithDbAsync(async db =>
        {
            await TestDatabaseHelper.CreateUserAsync(db, AdminId, "admin850@example.com", TestRoles.SuperAdmin);
            await TestDatabaseHelper.CreateCompanyAsync(db, 100, "Công ty Blog");
            await TestDatabaseHelper.CreateEmployerAsync(db, EmployerUserId, EmployerUserId, 100);
            await TestDatabaseHelper.CreateCandidateAsync(db, CandidateId);
        });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private Task<int> SeedAsync(string slug, string title = "Bài viết", bool published = true, bool deleted = false,
        string category = "Kinh nghiệm phỏng vấn", int views = 0, string summary = "Tóm tắt", string? tags = null,
        DateTime? publishedAt = null) =>
        _factory.WithDbAsync(async db =>
        {
            var a = new Article
            {
                Title = title, Slug = slug, Summary = summary, ContentHtml = $"<p>{slug}</p>", Category = category, Tags = tags,
                IsPublished = published, ViewCount = views, PublishedAt = published ? publishedAt ?? DateTime.Now : null,
                DeletedAt = deleted ? DateTime.Now : null, AuthorName = "Ban Biên Tập HR", ReadingTimeMinutes = 5,
            };
            db.Articles.Add(a);
            await db.SaveChangesAsync();
            return a.Id;
        });

    private Task<int> CountAsync() => _factory.WithDbAsync(db => db.Articles.CountAsync());

    private static object Body(string title = "Bí quyết phỏng vấn", bool published = true) => new
    {
        title, slug = "", summary = "Tóm tắt", contentHtml = "<p>Nội dung</p>", thumbnailUrl = (string?)null,
        category = "Kinh nghiệm phỏng vấn", tags = "cv, phỏng vấn", authorName = "Ban Biên Tập", isPublished = published,
        readingTimeMinutes = 6, seoTitle = (string?)null, seoDescription = (string?)null, seoKeywords = (string?)null,
    };

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<ApiResponse<object>>())?.Error?.Code;

    private Task<PagedResult<ArticleSummaryDto>> ListAsync(string query = "") =>
        _factory.CreateAnonymousClient().GetFromJsonAsync<ApiResponse<PagedResult<ArticleSummaryDto>>>("/api/v1/articles" + query)
            .ContinueWith(t => t.Result!.Data!);

    // ------------------------------------------------------------------ GET /articles

    // ART-IT-001
    [Fact]
    public async Task GetArticles_Khach_ChiBaiXuatBanChuaXoa()
    {
        var a = await SeedAsync("bai-a");
        var b = await SeedAsync("bai-b");
        await SeedAsync("bai-nhap", published: false);
        await SeedAsync("bai-xoa", deleted: true);

        var data = await ListAsync();

        data.Items.Select(i => i.Id).Should().BeEquivalentTo([a, b]);
        data.Meta.Total.Should().Be(2);
        data.Meta.PageSize.Should().Be(9);
    }

    // ART-IT-002
    [Fact]
    public async Task GetArticles_LocSapXepPhanTrangQuaQueryString()
    {
        var low = await SeedAsync("ky-nang-1", category: "Kỹ năng mềm", views: 5);
        var high = await SeedAsync("ky-nang-2", category: "Kỹ năng mềm", views: 50);
        await SeedAsync("khac", category: "Bí quyết viết CV", views: 999);

        var data = await ListAsync("?category=" + Uri.EscapeDataString("Kỹ năng mềm") + "&sortBy=popular&page=1&pageSize=100");

        data.Items.Select(i => i.Id).Should().Equal(high, low);
        data.Meta.PageSize.Should().Be(50);
    }

    // ART-IT-003
    [Fact]
    public async Task GetArticles_TimKiemTiengViet()
    {
        var byTitle = await SeedAsync("t1", title: "Mẹo phỏng vấn hiệu quả", publishedAt: DateTime.Now.AddMinutes(-1));
        var bySummary = await SeedAsync("t2", title: "Bài 2", summary: "Chuẩn bị cho buổi phỏng vấn", category: "Kỹ năng mềm",
            publishedAt: DateTime.Now.AddMinutes(-2));
        var byTag = await SeedAsync("t3", title: "Bài 3", category: "Kỹ năng mềm", tags: "cv, phỏng vấn",
            publishedAt: DateTime.Now.AddMinutes(-3));
        await SeedAsync("t4", title: "Lương thưởng", category: "Thị trường công nghệ", tags: "lương");

        var data = await ListAsync("?search=" + Uri.EscapeDataString("phỏng vấn"));

        data.Items.Select(i => i.Id).Should().BeEquivalentTo([byTitle, bySummary, byTag]);
    }

    // ------------------------------------------------------------------ GET /articles/{slug}

    // ART-IT-004
    [Fact]
    public async Task GetBySlug_BaiXuatBan_TangLuotXem()
    {
        var id = await SeedAsync("viet-cv");

        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/articles/viet-cv");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var dto = (await response.Content.ReadFromJsonAsync<ApiResponse<ArticleDetailDto>>())!.Data!;
        dto.ContentHtml.Should().Be("<p>viet-cv</p>");
        dto.ViewCount.Should().Be(1);
        (await _factory.WithDbAsync(db => db.Articles.AsNoTracking().SingleAsync(a => a.Id == id))).ViewCount.Should().Be(1);
    }

    // ART-IT-005, ART-IT-006
    [Theory]
    [InlineData("bai-nhap")]
    [InlineData("bai-xoa")]
    [InlineData("khong-co")]
    public async Task GetBySlug_NhapDaXoaHoacKhongTonTai_TraVe404(string slug)
    {
        await SeedAsync("bai-nhap", published: false);
        await SeedAsync("bai-xoa", deleted: true);

        var response = await _factory.CreateAnonymousClient().GetAsync($"/api/v1/articles/{slug}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("NOT_FOUND");
        (await _factory.WithDbAsync(db => db.Articles.SumAsync(a => a.ViewCount))).Should().Be(0);
    }

    // ------------------------------------------------------------------ GET /articles/categories

    private static readonly string[] Categories =
    [
        "Kinh nghiệm phỏng vấn", "Bí quyết viết CV", "Pháp luật lao động", "Xu hướng nghề nghiệp", "Kỹ năng mềm",
        "Thị trường công nghệ",
    ];

    // ART-IT-007
    [Fact]
    public async Task GetCategories_Khach_Tra6DanhMucCoDinh()
    {
        var data = await _factory.CreateAnonymousClient().GetFromJsonAsync<ApiResponse<List<string>>>("/api/v1/articles/categories");

        data!.Data.Should().Equal(Categories);
    }

    // ART-IT-008
    [Fact]
    public async Task GetCategories_CoBaiSlugCategories_VanTraDanhMuc()
    {
        await SeedAsync("categories");

        var response = await _factory.CreateAnonymousClient().GetAsync("/api/v1/articles/categories");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<List<string>>>())!.Data.Should().Equal(Categories);
    }

    // ------------------------------------------------------------------ POST /articles

    // ART-IT-009
    [Fact]
    public async Task Create_Admin_TaoBaiXuatBan()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.PostAsJsonAsync("/api/v1/articles", Body());

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var id = (await response.Content.ReadFromJsonAsync<ApiResponse<int>>())!.Data;
        id.Should().BePositive();
        var saved = await _factory.WithDbAsync(db => db.Articles.AsNoTracking().SingleAsync(a => a.Id == id));
        saved.Slug.Should().Be("bi-quyet-phong-van");
        saved.AuthorId.Should().Be(AdminId);
        saved.PublishedAt.Should().NotBeNull();
        (await _factory.CreateAnonymousClient().GetAsync("/api/v1/articles/bi-quyet-phong-van")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ART-IT-010
    [Fact]
    public async Task Create_ChuaDangNhap_TraVe401()
    {
        var response = await _factory.CreateAnonymousClient().PostAsJsonAsync("/api/v1/articles", Body());

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await CountAsync()).Should().Be(0);
    }

    // ART-IT-011
    [Theory]
    [InlineData(EmployerUserId)]
    [InlineData(CandidateId)]
    public async Task Create_NtdHoacUngVien_TraVe403(int userId)
    {
        var response = await (await _factory.CreateClientForUserAsync(userId)).PostAsJsonAsync("/api/v1/articles", Body());

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await CountAsync()).Should().Be(0);
    }

    // ART-IT-012
    [Fact]
    public async Task Create_ThieuTitle_TraVe400()
    {
        var admin = await _factory.CreateClientForUserAsync(AdminId);

        var response = await admin.PostAsJsonAsync("/api/v1/articles", new
        {
            summary = "Tóm tắt", contentHtml = "<p>x</p>", category = "Kỹ năng mềm", authorName = "A", isPublished = true,
            slug = "", readingTimeMinutes = 5,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CountAsync()).Should().Be(0);
    }

    // ------------------------------------------------------------------ PUT /articles/{id}

    // ART-IT-013
    [Fact]
    public async Task Update_Admin_DoiTieuDeGiuSlug()
    {
        var id = await SeedAsync("slug-cu", title: "Tiêu đề cũ");

        var response = await (await _factory.CreateClientForUserAsync(AdminId))
            .PutAsJsonAsync($"/api/v1/articles/{id}", Body(title: "Tiêu đề mới"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();
        var saved = await _factory.WithDbAsync(db => db.Articles.AsNoTracking().SingleAsync(a => a.Id == id));
        saved.Title.Should().Be("Tiêu đề mới");
        saved.Slug.Should().Be("slug-cu");
    }

    // ART-IT-014
    [Fact]
    public async Task Update_KhongTonTai_TraVe404()
    {
        var response = await (await _factory.CreateClientForUserAsync(AdminId)).PutAsJsonAsync("/api/v1/articles/99999", Body());

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>();
        body!.Error!.Code.Should().Be("NOT_FOUND");
        body.Error.Message.Should().Be("Không tìm thấy bài viết để cập nhật.");
    }

    // ART-IT-015, ART-IT-016
    [Theory]
    [InlineData(CandidateId, HttpStatusCode.Forbidden)]
    [InlineData(0, HttpStatusCode.Unauthorized)]
    public async Task Update_UngVienHoacKhach_BiChan(int userId, HttpStatusCode expected)
    {
        var id = await SeedAsync("slug-cu", title: "Tiêu đề cũ");
        var client = userId == 0 ? _factory.CreateAnonymousClient() : await _factory.CreateClientForUserAsync(userId);

        var response = await client.PutAsJsonAsync($"/api/v1/articles/{id}", Body(title: "Hack"));

        response.StatusCode.Should().Be(expected);
        (await _factory.WithDbAsync(db => db.Articles.AsNoTracking().SingleAsync(a => a.Id == id))).Title.Should().Be("Tiêu đề cũ");
    }

    // ------------------------------------------------------------------ DELETE /articles/{id}

    // ART-IT-017
    [Fact]
    public async Task Delete_Admin_XoaMemVaAnKhoiSitemap()
    {
        var id = await SeedAsync("bai-xoa-di");
        var anon = _factory.CreateAnonymousClient();
        (await anon.GetStringAsync("/sitemap.xml")).Should().Contain("/blog/bai-xoa-di");

        var response = await (await _factory.CreateClientForUserAsync(AdminId)).DeleteAsync($"/api/v1/articles/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<ApiResponse<bool>>())!.Data.Should().BeTrue();
        (await _factory.WithDbAsync(db => db.Articles.AsNoTracking().SingleAsync(a => a.Id == id))).DeletedAt.Should().NotBeNull();
        (await anon.GetAsync("/api/v1/articles/bai-xoa-di")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await anon.GetStringAsync("/sitemap.xml")).Should().NotContain("/blog/bai-xoa-di");
    }

    // ART-IT-018
    [Fact]
    public async Task Delete_KhongTonTai_TraVe404()
    {
        var response = await (await _factory.CreateClientForUserAsync(AdminId)).DeleteAsync("/api/v1/articles/99999");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ErrorCodeAsync(response)).Should().Be("NOT_FOUND");
    }

    // ART-IT-019
    [Fact]
    public async Task Delete_NhaTuyenDung_TraVe403()
    {
        var id = await SeedAsync("bai-a");

        var response = await (await _factory.CreateClientForUserAsync(EmployerUserId)).DeleteAsync($"/api/v1/articles/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await _factory.WithDbAsync(db => db.Articles.AsNoTracking().SingleAsync(a => a.Id == id))).DeletedAt.Should().BeNull();
    }
}
