using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Api.Controllers;
using HR.Application.Common.Models;
using HR.Domain.Enums;
using HR.Domain.Reference;
using HR.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HR.UnitTests.MasterData.MasterDataTestData;

namespace HR.UnitTests.MasterData;

/// <summary>MetaController: danh mục tỉnh / ngành công khai kèm số tin đang tuyển, gộp mã cũ về mã chuẩn.</summary>
public class MetaControllerTests : IDisposable
{
    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly MetaController _controller;

    public MetaControllerTests() => _controller = new MetaController(_context);

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private static List<T> Data<T>(IActionResult result)
    {
        var ok = result.Should().BeOfType<OkObjectResult>().Subject;
        var body = ok.Value.Should().BeOfType<ApiResponse<List<T>>>().Subject;
        body.Success.Should().BeTrue();
        return body.Data!;
    }

    // MD-UT-037
    [Fact]
    public async Task GetProvinces_DuDanhMucVaDemTinGopMaCu()
    {
        _context.Jobs.AddRange(
            Job(1, provinceCode: "HN"),
            Job(2, provinceCode: "ha-noi"),
            Job(3, provinceCode: "ho-chi-minh"),
            Job(4, JobStatus.DRAFT, provinceCode: "ha-noi"),
            Job(5, expiredAt: DateTime.Now.AddDays(-1), provinceCode: "ha-noi"),
            Job(6, provinceCode: null));
        _context.SaveChanges();

        var items = Data<ProvinceMetaDto>(await _controller.GetProvinces(CancellationToken.None));

        items.Select(i => i.Code).Should().Equal(AdministrativeReference.Provinces.Select(p => p.Code));
        items.Should().HaveCount(34);
        items.Single(i => i.Code == "ha-noi").JobCount.Should().Be(2);
        items.Single(i => i.Code == "ho-chi-minh").JobCount.Should().Be(1);
        items.Where(i => i.Code != "ha-noi" && i.Code != "ho-chi-minh").Should().OnlyContain(i => i.JobCount == 0);
        items.Should().OnlyContain(i => i.LegacyNames != null && i.Aliases != null && !string.IsNullOrEmpty(i.Type));
        var hcm = items.Single(i => i.Code == "ho-chi-minh");
        var reference = AdministrativeReference.Provinces.Single(p => p.Code == "ho-chi-minh");
        hcm.LegacyNames.Should().Equal(reference.LegacyNames);
        hcm.Aliases.Should().Equal(reference.Aliases);
        hcm.Type.Should().Be(reference.Type);
    }

    // MD-UT-038
    [Fact]
    public async Task GetProvinces_MaKhongThuocDanhMuc_KhongLamLoi()
    {
        _context.Jobs.Add(Job(1, provinceCode: "xyz"));
        _context.SaveChanges();

        var items = Data<ProvinceMetaDto>(await _controller.GetProvinces(CancellationToken.None));

        items.Should().HaveCount(34);
        items.Should().NotContain(i => i.Code == "xyz");
        items.Should().OnlyContain(i => i.JobCount == 0);
    }

    // MD-UT-039
    [Fact]
    public async Task GetIndustries_DuDanhMucVaDemTinGopMaCu()
    {
        _context.Jobs.AddRange(
            Job(1, categoryCode: "IT"),
            Job(2, categoryCode: "SOFTWARE"),
            Job(3, categoryCode: "cong-nghe-thong-tin"),
            Job(4, categoryCode: "IT", deletedAt: DateTime.Now));
        _context.SaveChanges();

        var items = Data<IndustryMetaDto>(await _controller.GetIndustries(CancellationToken.None));

        items.Should().HaveCount(36);
        items.Select(i => i.Code).Should().Equal(AdministrativeReference.Categories.Select(c => c.Code));
        items.Single(i => i.Code == "cong-nghe-thong-tin").JobCount.Should().Be(3);
        items.Where(i => i.Code != "cong-nghe-thong-tin").Should().OnlyContain(i => i.JobCount == 0);
    }

    // MD-UT-040
    [Fact]
    public async Task GetIndustries_KhongCoTin_MoiNganhBang0()
    {
        var items = Data<IndustryMetaDto>(await _controller.GetIndustries(CancellationToken.None));

        items.Should().HaveCount(36);
        items.Should().OnlyContain(i => i.JobCount == 0);
    }
}
