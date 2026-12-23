using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.API.Controllers;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Models;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.MasterData;

/// <summary>MasterDataController: đọc có cache, tạo / sửa / xoá mềm và làm mới cache, chống trùng (Type, Code).</summary>
public class MasterDataControllerTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ICacheService _cache = Substitute.For<ICacheService>();
    private readonly MasterDataController _controller;

    public MasterDataControllerTests()
    {
        _context = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _controller = new MasterDataController(_context, _cache);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private MasterDataCategory Add(int id, string type, string code, int sort = 0, DateTime? deletedAt = null, string? name = null)
    {
        var item = new MasterDataCategory
        {
            Id = id, Type = type, Code = code, Name = name ?? code, SortOrder = sort, DeletedAt = deletedAt, IsActive = true
        };
        _context.MasterDataCategories.Add(item);
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
        return item;
    }

    private static T OkData<T>(IActionResult result)
    {
        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var body = ok.Value.Should().BeOfType<ApiResponse<object>>().Subject;
        body.Success.Should().BeTrue();
        return body.Data.Should().BeAssignableTo<T>().Subject;
    }

    private static void ShouldBeNotFound(IActionResult result)
    {
        var nf = result.Should().BeOfType<NotFoundObjectResult>().Subject;
        var body = nf.Value.Should().BeOfType<ApiResponse<object>>().Subject;
        body.Success.Should().BeFalse();
        body.Error!.Code.Should().Be("NOT_FOUND");
        body.Error.Message.Should().Be("Không tìm thấy danh mục");
    }

    private static MasterDataCategoryDto Dto(string type, string code, string name = "Tên", bool isActive = true) =>
        new() { Type = type, Code = code, Name = name, Description = "Mô tả", SortOrder = 3, IsActive = isActive };

    // ---------------------------------------------------------------- GetAll

    // MD-UT-018
    [Fact]
    public async Task GetAll_ChuaCoCache_BoMucDaXoaSapXepVaGhiCache()
    {
        Add(1, "SKILL", "REACT", sort: 2);
        Add(2, "SKILL", "DOTNET", sort: 1);
        Add(3, "JOB_LEVEL", "SENIOR", sort: 5);
        Add(4, "SKILL", "OLD", sort: 0, deletedAt: DateTime.Now);

        var items = OkData<List<MasterDataCategory>>(await _controller.GetAll(null));

        items.Select(i => i.Id).Should().Equal(3, 2, 1);
        await _cache.Received(1).SetAsync("masterdata:all:all", Arg.Any<List<MasterDataCategory>>(),
            TimeSpan.FromHours(1), Arg.Any<CancellationToken>());
    }

    // MD-UT-019
    [Fact]
    public async Task GetAll_LocTheoType_ChiTraDungLoaiVaKhoaCacheRieng()
    {
        Add(1, "SKILL", "REACT", sort: 2);
        Add(2, "JOB_LEVEL", "SENIOR");
        Add(3, "SKILL", "DOTNET", sort: 1);

        var items = OkData<List<MasterDataCategory>>(await _controller.GetAll("SKILL"));

        items.Select(i => i.Id).Should().Equal(3, 1);
        items.Should().OnlyContain(i => i.Type == "SKILL");
        await _cache.Received(1).GetAsync<List<MasterDataCategory>>("masterdata:all:SKILL", Arg.Any<CancellationToken>());
        await _cache.Received(1).SetAsync("masterdata:all:SKILL", Arg.Any<List<MasterDataCategory>>(),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // MD-UT-020
    [Fact]
    public async Task GetAll_CoCache_TraCacheKhongTruyVan()
    {
        Add(1, "SKILL", "REACT");
        var cached = new List<MasterDataCategory> { new() { Id = 99, Type = "X", Code = "Y", Name = "Z" } };
        _cache.GetAsync<List<MasterDataCategory>>("masterdata:all:all", Arg.Any<CancellationToken>()).Returns(cached);

        var items = OkData<List<MasterDataCategory>>(await _controller.GetAll(null));

        items.Should().BeSameAs(cached);
        await _cache.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<List<MasterDataCategory>>(),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------- GetTypes

    // MD-UT-021
    [Fact]
    public async Task GetTypes_TraLoaiKhongTrungTangDanBoMucDaXoa()
    {
        Add(1, "SKILL", "A");
        Add(2, "SKILL", "B");
        Add(3, "JOB_LEVEL", "C");
        Add(4, "LOCATION", "D", deletedAt: DateTime.Now);

        var types = OkData<List<string>>(await _controller.GetTypes());

        types.Should().Equal("JOB_LEVEL", "SKILL");
        await _cache.Received(1).SetAsync("masterdata:types", Arg.Any<List<string>>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // MD-UT-022
    [Fact]
    public async Task GetTypes_CoCache_TraCache()
    {
        _cache.GetAsync<List<string>>("masterdata:types", Arg.Any<CancellationToken>()).Returns(new List<string> { "A" });

        var types = OkData<List<string>>(await _controller.GetTypes());

        types.Should().Equal("A");
        await _cache.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<List<string>>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------- GetById

    // MD-UT-023
    [Fact]
    public async Task GetById_TonTai_TraVaGhiCache()
    {
        Add(5, "SKILL", "REACT");

        var item = OkData<MasterDataCategory>(await _controller.GetById(5));

        item.Id.Should().Be(5);
        item.Code.Should().Be("REACT");
        await _cache.Received(1).SetAsync("masterdata:5", Arg.Any<MasterDataCategory>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // MD-UT-024
    [Theory]
    [InlineData(999)]
    [InlineData(6)]
    public async Task GetById_KhongTonTaiHoacDaXoa_TraNotFound(int id)
    {
        Add(6, "SKILL", "OLD", deletedAt: DateTime.Now);

        ShouldBeNotFound(await _controller.GetById(id));
        await _cache.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<MasterDataCategory>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // MD-UT-025
    [Fact]
    public async Task GetById_CoCache_TraCache()
    {
        var cached = new MasterDataCategory { Id = 5, Type = "SKILL", Code = "CACHED", Name = "Từ cache" };
        _cache.GetAsync<MasterDataCategory>("masterdata:5", Arg.Any<CancellationToken>()).Returns(cached);

        var item = OkData<MasterDataCategory>(await _controller.GetById(5)); // DB trống: chỉ có thể lấy từ cache

        item.Should().BeSameAs(cached);
        await _cache.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<MasterDataCategory>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    // ---------------------------------------------------------------- Create

    // MD-UT-026
    [Fact]
    public async Task Create_HopLe_LuuIsActiveTrueVaXoaCache()
    {
        var dto = Dto("SKILL", "GO", "Go", isActive: false);

        var created = OkData<MasterDataCategory>(await _controller.Create(dto));

        var saved = await _context.MasterDataCategories.AsNoTracking().SingleAsync();
        saved.Id.Should().Be(created.Id);
        saved.Type.Should().Be("SKILL");
        saved.Code.Should().Be("GO");
        saved.Name.Should().Be("Go");
        saved.Description.Should().Be("Mô tả");
        saved.SortOrder.Should().Be(3);
        saved.IsActive.Should().BeTrue();
        await _cache.Received(1).RemoveByPrefixAsync("masterdata", Arg.Any<CancellationToken>());
    }

    // MD-UT-034 [BUG-MD-02]
    [Fact]
    public async Task Create_TrungCodeTrongCungType_TraConflict()
    {
        Add(1, "SKILL", "REACT");

        var act = () => _controller.Create(Dto("SKILL", "REACT"));

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("MASTER_DATA_CODE_DUPLICATED");
        (await _context.MasterDataCategories.CountAsync()).Should().Be(1);
        await _cache.DidNotReceive().RemoveByPrefixAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // MD-UT-035
    [Theory]
    [InlineData("JOB_LEVEL", false)] // khác Type
    [InlineData("SKILL", true)]      // mục SKILL/REACT cũ đã xoá mềm
    public async Task Create_TrungCodeKhacTypeHoacMucCuDaXoa_ChoPhep(string type, bool oldDeleted)
    {
        Add(1, "SKILL", "REACT", deletedAt: oldDeleted ? DateTime.Now : null);

        var result = await _controller.Create(Dto(type, "REACT"));

        result.Should().BeOfType<OkObjectResult>();
        (await _context.MasterDataCategories.CountAsync(m => m.Type == type && m.Code == "REACT" && m.DeletedAt == null))
            .Should().Be(1);
    }

    // ---------------------------------------------------------------- Update

    // MD-UT-027
    [Fact]
    public async Task Update_TonTai_CapNhatMoiTruongVaXoaCache()
    {
        Add(5, "SKILL", "REACT", sort: 1, name: "React");
        var dto = new MasterDataCategoryDto
        {
            Type = "JOB_LEVEL", Code = "SENIOR", Name = "Senior", Description = "Mới", SortOrder = 9, IsActive = false
        };

        OkData<MasterDataCategory>(await _controller.Update(5, dto));

        var saved = await _context.MasterDataCategories.AsNoTracking().SingleAsync(m => m.Id == 5);
        saved.Type.Should().Be("JOB_LEVEL");
        saved.Code.Should().Be("SENIOR");
        saved.Name.Should().Be("Senior");
        saved.Description.Should().Be("Mới");
        saved.SortOrder.Should().Be(9);
        saved.IsActive.Should().BeFalse();
        await _cache.Received(1).RemoveByPrefixAsync("masterdata", Arg.Any<CancellationToken>());
    }

    // MD-UT-028
    [Theory]
    [InlineData(999)]
    [InlineData(6)]
    public async Task Update_KhongTonTaiHoacDaXoa_TraNotFound(int id)
    {
        Add(6, "SKILL", "OLD", deletedAt: DateTime.Now);

        ShouldBeNotFound(await _controller.Update(id, Dto("SKILL", "NEW")));
        await _cache.DidNotReceive().RemoveByPrefixAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // MD-UT-036 [BUG-MD-02]
    [Fact]
    public async Task Update_DoiCodeTrungMucKhac_TraConflict()
    {
        Add(1, "SKILL", "REACT");
        Add(2, "SKILL", "VUE");

        var act = () => _controller.Update(2, Dto("SKILL", "REACT"));

        (await act.Should().ThrowAsync<ConflictException>()).Which.Code.Should().Be("MASTER_DATA_CODE_DUPLICATED");
        _context.ChangeTracker.Clear();
        (await _context.MasterDataCategories.SingleAsync(m => m.Id == 2)).Code.Should().Be("VUE");
        await _cache.DidNotReceive().RemoveByPrefixAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Update_GiuNguyenCodeCuaChinhNo_KhongBaoTrung()
    {
        Add(1, "SKILL", "REACT");

        var result = await _controller.Update(1, Dto("SKILL", "REACT", "React mới"));

        result.Should().BeOfType<OkObjectResult>();
    }

    // ---------------------------------------------------------------- Delete

    // MD-UT-029
    [Fact]
    public async Task Delete_TonTai_XoaMemVaXoaCache()
    {
        Add(5, "SKILL", "REACT");

        OkData<bool>(await _controller.Delete(5)).Should().BeTrue();

        var saved = await _context.MasterDataCategories.AsNoTracking().SingleAsync(m => m.Id == 5);
        saved.DeletedAt.Should().NotBeNull();
        await _cache.Received(1).RemoveByPrefixAsync("masterdata", Arg.Any<CancellationToken>());
    }

    // MD-UT-030
    [Theory]
    [InlineData(999)]
    [InlineData(6)]
    public async Task Delete_KhongTonTaiHoacDaXoa_TraNotFound(int id)
    {
        var deletedAt = new DateTime(2025, 1, 2, 3, 4, 5);
        Add(6, "SKILL", "OLD", deletedAt: deletedAt);

        ShouldBeNotFound(await _controller.Delete(id));

        (await _context.MasterDataCategories.AsNoTracking().SingleAsync(m => m.Id == 6)).DeletedAt.Should().Be(deletedAt);
        await _cache.DidNotReceive().RemoveByPrefixAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
