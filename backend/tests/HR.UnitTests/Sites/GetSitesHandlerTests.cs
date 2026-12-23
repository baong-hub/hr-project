using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Sites.Queries.GetSites;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.UnitTests.Sites;

/// <summary>GetSitesHandler: danh sách chi nhánh đang hoạt động kèm thông tin công ty (BR-10 module MasterData).</summary>
public class GetSitesHandlerTests : IDisposable
{
    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void SeedCompany()
    {
        _context.Companies.Add(new Company { Id = 1, Code = "C1", Name = "Công ty A", Description = "Mô tả A" });
        _context.SaveChanges();
    }

    private Task<HR.Application.Common.Models.ApiResponse<System.Collections.Generic.List<SiteDto>>> Run() =>
        new GetSitesHandler(_context).Handle(new GetSitesQuery(), CancellationToken.None);

    // MD-UT-001
    [Fact]
    public async Task Handle_ChiLayChiNhanhDangHoatDong_SapXepTheoId()
    {
        SeedCompany();
        _context.Sites.AddRange(
            new Site { Id = 3, Code = "S3", Name = "Ba", CompanyId = 1, IsActive = true },
            new Site { Id = 1, Code = "S1", Name = "Một", CompanyId = 1, IsActive = true },
            new Site { Id = 2, Code = "S2", Name = "Hai", CompanyId = 1, IsActive = false });
        _context.SaveChanges();

        var result = await Run();

        result.Success.Should().BeTrue();
        result.Data!.Select(s => s.Id).Should().Equal(1, 3);
    }

    // MD-UT-002
    [Fact]
    public async Task Handle_AnhXaDayDuThongTinVaCongTy()
    {
        SeedCompany();
        _context.Sites.Add(new Site
        {
            Id = 7, Code = "HN01", Name = "Chi nhánh Hà Nội", Address = "1 Tràng Tiền", RegisteredName = "CN Hà Nội - Cty A",
            CompanyId = 1, IsActive = true
        });
        _context.SaveChanges();

        var dto = (await Run()).Data!.Single();

        dto.Should().Be(new SiteDto(7, "HN01", "Chi nhánh Hà Nội", "1 Tràng Tiền", "CN Hà Nội - Cty A", "Công ty A", "Mô tả A"));
    }

    // MD-UT-003
    [Fact]
    public async Task Handle_KhongCoChiNhanh_TraDanhSachRong()
    {
        var result = await Run();

        result.Success.Should().BeTrue();
        result.Data.Should().NotBeNull().And.BeEmpty();
    }
}
