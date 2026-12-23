using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.UnitTests.Infrastructure;

/// <summary>
/// [BUG-INTG-01][BUG-RBAC-01] SaveChangesAsync không còn ép IsActive = true cho bản ghi mới:
/// giá trị gán tường minh được giữ nguyên, không gán thì lấy mặc định của entity (true).
/// </summary>
public class ApplicationDbContextAuditTests : IDisposable
{
    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    // INTG-UT-047
    [Fact]
    public async Task SaveChanges_ThemMoiIsActiveFalse_GiuNguyenFalse()
    {
        _context.Users.Add(new User { Id = 1, Username = "cho_kich_hoat", Email = "a@x.vn", IsActive = false });

        await _context.SaveChangesAsync(CancellationToken.None);

        (await _context.Users.AsNoTracking().SingleAsync(u => u.Id == 1)).IsActive.Should().BeFalse();
    }

    // INTG-UT-048
    [Fact]
    public async Task SaveChanges_ThemMoiKhongGanIsActive_LayMacDinhEntity()
    {
        _context.Users.Add(new User { Id = 1, Username = "binh_thuong", Email = "b@x.vn" });
        _context.Sites.Add(new Site { Id = 1, Name = "Hà Nội" });

        await _context.SaveChangesAsync(CancellationToken.None);

        (await _context.Users.AsNoTracking().SingleAsync(u => u.Id == 1)).IsActive.Should().BeTrue();
        (await _context.Sites.AsNoTracking().SingleAsync(s => s.Id == 1)).IsActive.Should().BeTrue();
    }

    // INTG-UT-044
    [Fact]
    public async Task SaveChanges_ThemMoiChuaCoCreatedAt_GanCreatedAtVaUpdatedAt()
    {
        var before = DateTime.Now.AddSeconds(-1);
        _context.Sites.Add(new Site { Id = 1, Name = "Hà Nội", CreatedAt = default, UpdatedAt = default });

        await _context.SaveChangesAsync(CancellationToken.None);

        var site = await _context.Sites.AsNoTracking().SingleAsync(s => s.Id == 1);
        site.CreatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.Now.AddSeconds(1));
        site.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.Now.AddSeconds(1));
    }

    // INTG-UT-045
    [Fact]
    public async Task SaveChanges_ThemMoiCoCreatedAt_GiuNguyenCreatedAt()
    {
        var created = new DateTime(2025, 1, 1);
        _context.Sites.Add(new Site { Id = 1, Name = "Hà Nội", CreatedAt = created });

        await _context.SaveChangesAsync(CancellationToken.None);

        (await _context.Sites.AsNoTracking().SingleAsync(s => s.Id == 1)).CreatedAt.Should().Be(created);
    }

    // INTG-UT-046
    [Fact]
    public async Task SaveChanges_SuaBanGhi_CapNhatUpdatedAtGiuCreatedAt()
    {
        var created = new DateTime(2025, 1, 1);
        var site = new Site { Id = 1, Name = "Hà Nội", CreatedAt = created };
        _context.Sites.Add(site);
        await _context.SaveChangesAsync(CancellationToken.None);
        var firstUpdatedAt = site.UpdatedAt;
        await Task.Delay(30);

        site.Name = "Hồ Chí Minh";
        await _context.SaveChangesAsync(CancellationToken.None);

        var saved = await _context.Sites.AsNoTracking().SingleAsync(s => s.Id == 1);
        saved.CreatedAt.Should().Be(created);
        saved.UpdatedAt.Should().BeAfter(firstUpdatedAt);
    }

    // RBAC-UT-123
    [Fact]
    public async Task SaveChanges_ThemEntityIsActiveFalse_GiuNguyenFalse()
    {
        _context.Roles.Add(new Role { Id = 10, Name = "Vai trò nháp", IsActive = false });
        _context.Menus.Add(new Menu { Id = 10, Code = "DRAFT", Name = "Menu nháp", IsActive = false });
        _context.Permissions.Add(new Permission { Id = 10, Code = "draft:view", Name = "Quyền nháp", MenuId = 10, IsActive = false });
        _context.Departments.Add(new Department { Id = 10, Code = "KT", Name = "Kế toán", IsActive = false });

        await _context.SaveChangesAsync(CancellationToken.None);

        (await _context.Roles.AsNoTracking().SingleAsync(r => r.Id == 10)).IsActive.Should().BeFalse();
        (await _context.Menus.AsNoTracking().SingleAsync(m => m.Id == 10)).IsActive.Should().BeFalse();
        (await _context.Permissions.AsNoTracking().SingleAsync(p => p.Id == 10)).IsActive.Should().BeFalse();
        (await _context.Departments.AsNoTracking().SingleAsync(d => d.Id == 10)).IsActive.Should().BeFalse();
    }
}
