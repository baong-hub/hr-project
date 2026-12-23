using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.API.Controllers;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.MasterData;

/// <summary>[BUG-MD-01] Type/Code/Name bắt buộc, giới hạn độ dài 50/50/255/500 → 400 VALIDATION_FAILED.</summary>
public class MasterDataValidationTests : IDisposable
{
    private readonly ApplicationDbContext _context;
    private readonly ICacheService _cache = Substitute.For<ICacheService>();
    private readonly MasterDataController _controller;

    public MasterDataValidationTests()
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

    private static MasterDataCategoryDto Valid() => new() { Type = "JOB_LEVEL", Code = "SENIOR", Name = "Senior", Description = "Cấp cao" };

    // MD-UT-031
    [Theory]
    [InlineData("", "SENIOR", "Senior", "type")]
    [InlineData("JOB_LEVEL", "  ", "Senior", "code")]
    [InlineData("JOB_LEVEL", "SENIOR", "", "name")]
    public async Task Create_ThieuTruongBatBuoc_TraLoiValidation(string type, string code, string name, string field)
    {
        var dto = Valid();
        dto.Type = type; dto.Code = code; dto.Name = name;

        var act = () => _controller.Create(dto);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainKey(field);
        (await _context.MasterDataCategories.CountAsync()).Should().Be(0);
        await _cache.DidNotReceive().RemoveByPrefixAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // MD-UT-032
    [Theory]
    [InlineData("type", 51)]
    [InlineData("code", 51)]
    [InlineData("name", 256)]
    [InlineData("description", 501)]
    public async Task Create_VuotDoDai_TraLoiValidation(string field, int length)
    {
        var dto = Valid();
        var value = new string('a', length);
        switch (field)
        {
            case "type": dto.Type = value; break;
            case "code": dto.Code = value; break;
            case "name": dto.Name = value; break;
            default: dto.Description = value; break;
        }

        var act = () => _controller.Create(dto);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainKey(field);
        (await _context.MasterDataCategories.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Create_DungGioiHan_LuuThanhCong()
    {
        var dto = new MasterDataCategoryDto
        {
            Type = new string('t', 50), Code = new string('c', 50), Name = new string('n', 255), Description = new string('d', 500)
        };

        await _controller.Create(dto);

        (await _context.MasterDataCategories.CountAsync()).Should().Be(1);
    }

    // MD-UT-033
    [Fact]
    public async Task Update_ThieuTruongBatBuoc_TraLoiValidation()
    {
        _context.MasterDataCategories.Add(new MasterDataCategory { Id = 1, Type = "JOB_LEVEL", Code = "JR", Name = "Junior" });
        await _context.SaveChangesAsync();
        var dto = Valid();
        dto.Name = "";

        var act = () => _controller.Update(1, dto);

        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainKey("name");
        (await _context.MasterDataCategories.AsNoTracking().SingleAsync()).Name.Should().Be("Junior");
    }
}
