using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Articles.Commands;
using HR.Application.Articles.Dtos;
using HR.Application.Articles.Queries;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.Articles;

/// <summary>Test module Cẩm nang nghề nghiệp (Articles): tạo / sửa / xoá bài viết, danh sách và chi tiết theo slug.</summary>
public class ArticleHandlersTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser = Substitute.For<ICurrentUserService>();

    public ArticleHandlersTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        _currentUser.UserId.Returns(7);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private static ArticleUpsertDto Dto(
        string title = "  Bí quyết phỏng vấn  ",
        string slug = "",
        string category = "  Phỏng vấn  ",
        string? tags = " cv, phỏng vấn ",
        string author = "  Nguyễn Biên Tập  ",
        bool published = true,
        int readingTime = 8) =>
        new(title, slug, "  Tóm tắt  ", "<p>Nội dung</p>", "/img/a.png", category, tags, author, published, readingTime,
            " SEO title ", " SEO desc ", " seo, kw ");

    private Article AddArticle(int id, string title, string? category = "Kỹ năng", string? tags = null, bool published = true,
        int views = 0, DateTime? publishedAt = null, DateTime? deletedAt = null, string? slug = null, string summary = "Tóm tắt")
    {
        var article = new Article
        {
            Id = id, Title = title, Slug = slug ?? $"bai-{id}", Summary = summary, ContentHtml = "<p>x</p>",
            Category = category!, Tags = tags, IsPublished = published, ViewCount = views,
            PublishedAt = publishedAt, DeletedAt = deletedAt, CreatedAt = new DateTime(2026, 1, 1).AddDays(id),
            SeoTitle = "seo", SeoDescription = "desc", SeoKeywords = "kw", ReadingTimeMinutes = 6, AuthorName = "Tác giả"
        };
        _context.Articles.Add(article);
        _context.SaveChanges();
        return article;
    }

    private Task<int> Create(ArticleUpsertDto dto) =>
        new CreateArticleHandler(_context, _currentUser).Handle(new CreateArticleCommand(dto), CancellationToken.None);

    // =====================================================================
    // CreateArticle
    // =====================================================================

    [Fact]
    public async Task Create_DayDuThongTin_LuuDaTrimVaSlugTuTieuDeTiengViet()
    {
        var id = await Create(Dto());

        var a = await _context.Articles.SingleAsync(x => x.Id == id);
        a.Title.Should().Be("Bí quyết phỏng vấn");
        a.Slug.Should().Be("bi-quyet-phong-van");
        a.Summary.Should().Be("Tóm tắt");
        a.ContentHtml.Should().Be("<p>Nội dung</p>");
        a.ThumbnailUrl.Should().Be("/img/a.png");
        a.Category.Should().Be("Phỏng vấn");
        a.Tags.Should().Be("cv, phỏng vấn");
        a.AuthorId.Should().Be(7);
        a.AuthorName.Should().Be("Nguyễn Biên Tập");
        a.IsPublished.Should().BeTrue();
        a.PublishedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));
        a.ReadingTimeMinutes.Should().Be(8);
        a.SeoTitle.Should().Be("SEO title");
        a.SeoDescription.Should().Be("SEO desc");
        a.SeoKeywords.Should().Be("seo, kw");
    }

    [Theory]
    [InlineData("Đường đến thành công: Lương 2.000$!", "duong-den-thanh-cong-luong-2000")]
    [InlineData("Ứng xử ở Ý, Ở ỹ ỵ", "ung-xu-o-y-o-y-y")]
    [InlineData("   nhiều    khoảng   trắng  ", "nhieu-khoang-trang")]
    [InlineData("--- Gạch đầu ---", "gach-dau")]
    [InlineData("ÉÈẺẼẸ ÊẾỀỂỄỆ ÍÌỈĨỊ ÚÙỦŨỤ ƯỨỪỬỮỰ", "eeeee-eeeeee-iiiii-uuuuu-uuuuuu")]
    public async Task Create_SinhSlug_BoDauTiengVietVaKyTuDacBiet(string title, string expected)
    {
        var id = await Create(Dto(title: title));

        (await _context.Articles.FindAsync(id))!.Slug.Should().Be(expected);
    }

    [Fact]
    public async Task Create_CoSlugRieng_DungSlugDoSauKhiChuanHoa()
    {
        var id = await Create(Dto(slug: "Slug Tự Đặt"));

        (await _context.Articles.FindAsync(id))!.Slug.Should().Be("slug-tu-dat");
    }

    [Theory]
    [InlineData("!!!")] // chỉ toàn ký tự đặc biệt -> chuỗi rỗng
    [InlineData("   ")] // tiêu đề trống
    public async Task Create_KhongSinhDuocSlug_DungChuoiNgauNhien8KyTu(string title)
    {
        var id = await Create(Dto(title: title));

        (await _context.Articles.FindAsync(id))!.Slug.Should().MatchRegex("^[0-9a-f]{8}$");
    }

    [Fact]
    public async Task Create_SlugTrung_ThemHauToTangDan()
    {
        var id1 = await Create(Dto());
        var id2 = await Create(Dto());
        var id3 = await Create(Dto());

        var slugs = await _context.Articles.OrderBy(a => a.Id).Select(a => a.Slug).ToListAsync();
        slugs.Should().Equal("bi-quyet-phong-van", "bi-quyet-phong-van-1", "bi-quyet-phong-van-2");
        new[] { id1, id2, id3 }.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Create_ThieuThongTinPhu_DungMacDinh()
    {
        _currentUser.UserId.Returns(0); // không xác định người tạo

        var id = await Create(Dto(category: " ", tags: null, author: "", published: false, readingTime: 0));

        var a = (await _context.Articles.FindAsync(id))!;
        a.Category.Should().Be("Kinh nghiệm nghề nghiệp");
        a.AuthorName.Should().Be("Ban Biên Tập HR");
        a.AuthorId.Should().BeNull();
        a.Tags.Should().BeNull();
        a.IsPublished.Should().BeFalse();
        a.PublishedAt.Should().BeNull(); // bản nháp chưa có ngày xuất bản
        a.ReadingTimeMinutes.Should().Be(5);
    }

    // =====================================================================
    // UpdateArticle
    // =====================================================================

    [Fact]
    public async Task Update_BaiKhongTonTai_TraVeFalse()
    {
        var ok = await new UpdateArticleHandler(_context).Handle(new UpdateArticleCommand(999, Dto()), CancellationToken.None);

        ok.Should().BeFalse();
    }

    [Fact]
    public async Task Update_CapNhatDayDu_KhongDoiSlug()
    {
        AddArticle(1, "Cũ", slug: "slug-cu", published: false);

        var ok = await new UpdateArticleHandler(_context).Handle(new UpdateArticleCommand(1, Dto()), CancellationToken.None);

        ok.Should().BeTrue();
        var a = (await _context.Articles.FindAsync(1))!;
        a.Slug.Should().Be("slug-cu");
        a.Title.Should().Be("Bí quyết phỏng vấn");
        a.Summary.Should().Be("Tóm tắt");
        a.ContentHtml.Should().Be("<p>Nội dung</p>");
        a.ThumbnailUrl.Should().Be("/img/a.png");
        a.Category.Should().Be("Phỏng vấn");
        a.Tags.Should().Be("cv, phỏng vấn");
        a.AuthorName.Should().Be("Nguyễn Biên Tập");
        a.IsPublished.Should().BeTrue();
        a.PublishedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10)); // xuất bản lần đầu
        a.ReadingTimeMinutes.Should().Be(8);
        a.SeoTitle.Should().Be("SEO title");
        a.SeoDescription.Should().Be("SEO desc");
        a.SeoKeywords.Should().Be("seo, kw");
        a.UpdatedAt.Should().BeCloseTo(DateTime.Now, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Update_DaXuatBanTruocDo_GiuNgayXuatBanCu()
    {
        var firstPublished = new DateTime(2025, 5, 1);
        AddArticle(1, "Cũ", publishedAt: firstPublished);

        await new UpdateArticleHandler(_context).Handle(new UpdateArticleCommand(1, Dto()), CancellationToken.None);

        (await _context.Articles.FindAsync(1))!.PublishedAt.Should().Be(firstPublished);
    }

    [Fact]
    public async Task Update_ChuyenVeNhap_KhongDatNgayXuatBan_VaGiuDanhMucTacGiaCuKhiDeTrong()
    {
        AddArticle(1, "Cũ", category: "Kỹ năng", published: true);

        await new UpdateArticleHandler(_context).Handle(
            new UpdateArticleCommand(1, Dto(category: "", author: " ", published: false, readingTime: -1, tags: null)),
            CancellationToken.None);

        var a = (await _context.Articles.FindAsync(1))!;
        a.IsPublished.Should().BeFalse();
        a.PublishedAt.Should().BeNull();
        a.Category.Should().Be("Kỹ năng");
        a.AuthorName.Should().Be("Tác giả");
        a.ReadingTimeMinutes.Should().Be(5);
        a.Tags.Should().BeNull();
    }

    // =====================================================================
    // DeleteArticle
    // =====================================================================

    [Fact]
    public async Task Delete_BaiKhongTonTai_TraVeFalse()
    {
        (await new DeleteArticleHandler(_context).Handle(new DeleteArticleCommand(999), CancellationToken.None))
            .Should().BeFalse();
    }

    [Fact]
    public async Task Delete_XoaMem_DatDeletedAtVaAnKhoiDanhSach()
    {
        AddArticle(1, "Bài 1", publishedAt: DateTime.Now);

        var ok = await new DeleteArticleHandler(_context).Handle(new DeleteArticleCommand(1), CancellationToken.None);

        ok.Should().BeTrue();
        (await _context.Articles.FindAsync(1))!.DeletedAt.Should().NotBeNull();
        (await List(new GetArticlesQuery())).Items.Should().BeEmpty();
    }

    // =====================================================================
    // GetArticles
    // =====================================================================

    private Task<HR.Application.Common.Models.PagedResult<ArticleSummaryDto>> List(GetArticlesQuery query) =>
        new GetArticlesHandler(_context).Handle(query, CancellationToken.None);

    private void SeedList()
    {
        AddArticle(1, "Viết CV ấn tượng", "Kỹ năng", "cv; ứng tuyển", views: 50, publishedAt: new DateTime(2026, 3, 1));
        AddArticle(2, "Phỏng vấn kỹ thuật", "Phỏng vấn", "interview, kỹ thuật", views: 200, publishedAt: new DateTime(2026, 2, 1));
        AddArticle(3, "Đàm phán lương", "Kỹ năng", null, views: 10, publishedAt: null, summary: "Bí quyết tăng LƯƠNG"); // dùng CreatedAt
        AddArticle(4, "Bản nháp", "Kỹ năng", "cv", published: false, publishedAt: new DateTime(2026, 4, 1));
        AddArticle(5, "Đã xoá", "Kỹ năng", "cv", publishedAt: new DateTime(2026, 4, 2), deletedAt: DateTime.Now);
    }

    [Fact]
    public async Task List_MacDinh_ChiBaiDaXuatBanChuaXoa_MoiNhatTruoc()
    {
        SeedList();

        var result = await List(new GetArticlesQuery());

        // bài 3 không có PublishedAt -> xếp theo CreatedAt (2026-01-04)
        result.Items.Select(a => a.Id).Should().Equal(1, 2, 3);
        result.Meta.Total.Should().Be(3);
        result.Meta.Page.Should().Be(1);
        result.Meta.PageSize.Should().Be(9);

        var first = result.Items[0];
        first.Should().BeEquivalentTo(new ArticleSummaryDto(1, "Viết CV ấn tượng", "bai-1", "Tóm tắt", null, "Kỹ năng",
            ["cv", "ứng tuyển"], "Tác giả", new DateTime(2026, 3, 1), 50, 6));
        result.Items[2].Tags.Should().BeEmpty();
        result.Items[2].PublishedAt.Should().Be(new DateTime(2026, 1, 4));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("popular")]
    [InlineData("POPULAR")]
    public async Task List_SapXep(string? sortBy)
    {
        SeedList();

        var result = await List(new GetArticlesQuery(SortBy: sortBy));

        var expected = sortBy == null ? new[] { 1, 2, 3 } : new[] { 2, 1, 3 };
        result.Items.Select(a => a.Id).Should().Equal(expected);
    }

    [Theory]
    [InlineData("kỹ năng", new[] { 1, 3 })]
    [InlineData(" PHỎNG VẤN ", new[] { 2 })]
    [InlineData("all", new[] { 1, 2, 3 })]
    [InlineData("Tất cả", new[] { 1, 2, 3 })]
    [InlineData("", new[] { 1, 2, 3 })]
    [InlineData("Không có", new int[0])]
    public async Task List_LocTheoDanhMuc(string category, int[] expected)
    {
        SeedList();

        (await List(new GetArticlesQuery(Category: category))).Items.Select(a => a.Id).Should().Equal(expected);
    }

    [Theory]
    [InlineData("CV", new[] { 1 })]          // bài 4 (nháp) và 5 (đã xoá) cũng có tag cv nhưng không lấy
    [InlineData(" kỹ thuật ", new[] { 2 })]
    public async Task List_LocTheoTag(string tag, int[] expected)
    {
        SeedList();

        (await List(new GetArticlesQuery(Tag: tag))).Items.Select(a => a.Id).Should().Equal(expected);
    }

    [Theory]
    [InlineData("phỏng vấn", new[] { 2 })]   // theo tiêu đề / danh mục
    [InlineData("lương", new[] { 3 })]       // theo tóm tắt (không phân biệt hoa thường)
    [InlineData("kỹ năng", new[] { 1, 3 })]  // theo danh mục
    [InlineData("ứng tuyển", new[] { 1 })]   // theo tag
    [InlineData("không-tồn-tại", new int[0])]
    public async Task List_TimKiem(string search, int[] expected)
    {
        SeedList();

        (await List(new GetArticlesQuery(Search: search))).Items.Select(a => a.Id).Should().Equal(expected);
    }

    [Theory]
    [InlineData(0, 0, 1, 9)]     // trang < 1 -> 1, kích thước < 1 -> 9
    [InlineData(-5, -1, 1, 9)]
    [InlineData(2, 100, 2, 50)]  // tối đa 50
    [InlineData(3, 20, 3, 20)]
    public async Task List_ChuanHoaPhanTrang(int page, int pageSize, int expectedPage, int expectedSize)
    {
        var result = await List(new GetArticlesQuery(Page: page, PageSize: pageSize));

        result.Meta.Page.Should().Be(expectedPage);
        result.Meta.PageSize.Should().Be(expectedSize);
    }

    [Fact]
    public async Task List_PhanTrang_BoQuaDungSoBai()
    {
        for (var i = 1; i <= 5; i++) AddArticle(i, $"Bài {i}", publishedAt: new DateTime(2026, 1, i));

        var result = await List(new GetArticlesQuery(Page: 2, PageSize: 2));

        result.Items.Select(a => a.Id).Should().Equal(3, 2);
        result.Meta.Total.Should().Be(5);
    }

    // =====================================================================
    // GetArticleBySlug
    // =====================================================================

    private Task<ArticleDetailDto?> BySlug(string slug) =>
        new GetArticleBySlugHandler(_context).Handle(new GetArticleBySlugQuery(slug), CancellationToken.None);

    [Fact]
    public async Task BySlug_TimThay_TangLuotXemVaTraVeChiTiet()
    {
        AddArticle(1, "Viết CV", tags: "cv ; mẹo,, ", views: 9, publishedAt: new DateTime(2026, 3, 1), slug: "viet-cv");

        var dto = await BySlug("  VIET-CV ");

        dto.Should().NotBeNull();
        dto!.Id.Should().Be(1);
        dto.Title.Should().Be("Viết CV");
        dto.Slug.Should().Be("viet-cv");
        dto.Summary.Should().Be("Tóm tắt");
        dto.ContentHtml.Should().Be("<p>x</p>");
        dto.Category.Should().Be("Kỹ năng");
        dto.Tags.Should().Equal("cv", "mẹo");
        dto.AuthorName.Should().Be("Tác giả");
        dto.PublishedAt.Should().Be(new DateTime(2026, 3, 1));
        dto.ViewCount.Should().Be(10);
        dto.ReadingTimeMinutes.Should().Be(6);
        dto.SeoTitle.Should().Be("seo");
        dto.SeoDescription.Should().Be("desc");
        dto.SeoKeywords.Should().Be("kw");
        dto.CreatedAt.Should().Be(new DateTime(2026, 1, 2));
        (await _context.Articles.AsNoTracking().SingleAsync()).ViewCount.Should().Be(10);

        (await BySlug("viet-cv"))!.ViewCount.Should().Be(11);
    }

    [Fact]
    public async Task BySlug_ChuaCoNgayXuatBanVaKhongCoTag_DungCreatedAtVaTagRong()
    {
        AddArticle(1, "Bài", tags: null, publishedAt: null, slug: "bai");

        var dto = await BySlug("bai");

        dto!.PublishedAt.Should().Be(new DateTime(2026, 1, 2));
        dto.Tags.Should().BeEmpty();
    }

    [Theory]
    [InlineData("nhap")]     // chưa xuất bản
    [InlineData("da-xoa")]   // đã xoá mềm
    [InlineData("khong-co")] // không tồn tại
    public async Task BySlug_KhongHienThi_TraVeNullVaKhongTangLuotXem(string slug)
    {
        AddArticle(1, "Nháp", published: false, slug: "nhap");
        AddArticle(2, "Xoá", deletedAt: DateTime.Now, slug: "da-xoa");

        (await BySlug(slug)).Should().BeNull();
        (await _context.Articles.AsNoTracking().SumAsync(a => a.ViewCount)).Should().Be(0);
    }

    // ART-UT-027
    [Fact]
    public async Task BySlug_SlugHoaThuongVaKhoangTrang_VanTimThay()
    {
        AddArticle(1, "Viết CV", slug: "viet-cv", views: 3);

        var dto = await BySlug("  VIET-CV ");

        dto.Should().NotBeNull();
        dto!.Slug.Should().Be("viet-cv");
        dto.ViewCount.Should().Be(4);
        (await _context.Articles.AsNoTracking().SingleAsync()).ViewCount.Should().Be(4);
    }

    // =====================================================================
    // Bổ sung Create / List
    // =====================================================================

    // ART-UT-007
    [Fact]
    public async Task Create_SlugTrungBaiDaXoaMem_VanThemHauTo()
    {
        AddArticle(1, "abc", slug: "abc", deletedAt: DateTime.Now);

        var id = await Create(Dto(title: "abc"));

        (await _context.Articles.SingleAsync(a => a.Id == id)).Slug.Should().Be("abc-1");
    }

    // ART-UT-008
    [Fact]
    public async Task Create_ThoiGianDocAm_MacDinh5Phut()
    {
        var id = await Create(Dto(readingTime: -3));

        (await _context.Articles.SingleAsync(a => a.Id == id)).ReadingTimeMinutes.Should().Be(5);
    }

    // ART-UT-022
    [Fact]
    public async Task List_PopularCungLuotXem_UuTienNgayXuatBanMoiHon()
    {
        AddArticle(1, "Cũ", views: 10, publishedAt: new DateTime(2026, 1, 1));
        AddArticle(2, "Mới", views: 10, publishedAt: new DateTime(2026, 2, 1));

        (await List(new GetArticlesQuery(SortBy: "popular"))).Items.Select(a => a.Id).Should().Equal(2, 1);
    }

    // ART-UT-023
    [Fact]
    public async Task List_TagNhieuDauPhanCach_TachDungVaBoRong()
    {
        AddArticle(1, "Bài", tags: "a; b,, c", publishedAt: new DateTime(2026, 1, 1));

        (await List(new GetArticlesQuery())).Items.Single().Tags.Should().Equal("a", "b", "c");
    }
}
