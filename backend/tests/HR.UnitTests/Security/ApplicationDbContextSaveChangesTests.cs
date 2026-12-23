using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.UnitTests.Security;

/// <summary>ApplicationDbContext.SaveChangesAsync: IsActive mặc định, CreatedAt/UpdatedAt, log khi lỗi lưu (RBAC-UT-124 … 126).</summary>
public class ApplicationDbContextSaveChangesTests : IDisposable
{
    private readonly string _dbName = Guid.NewGuid().ToString();
    private readonly ApplicationDbContext _context;

    public ApplicationDbContextSaveChangesTests()
    {
        _context = NewContext();
    }

    private ApplicationDbContext NewContext() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(_dbName).Options);

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    // RBAC-UT-124
    [Fact]
    public async Task SaveChanges_ThemEntityKhongGanIsActive_MacDinhTheoEntity()
    {
        _context.Roles.Add(new Role { Id = 1, Name = "Mặc định" });
        _context.Menus.Add(new Menu { Id = 1, Code = "M", Name = "Menu" });
        _context.Permissions.Add(new Permission { Id = 1, Code = "x:view", Name = "Quyền" });

        await _context.SaveChangesAsync(CancellationToken.None);

        (await _context.Roles.AsNoTracking().SingleAsync()).IsActive.Should().BeTrue();
        (await _context.Menus.AsNoTracking().SingleAsync()).IsActive.Should().BeTrue();
        (await _context.Permissions.AsNoTracking().SingleAsync()).IsActive.Should().BeTrue();
    }

    // RBAC-UT-125
    [Fact]
    public async Task SaveChanges_ThemMoi_GanCreatedAtVaUpdatedAt()
    {
        var before = DateTime.Now.AddSeconds(-1);
        var role = new Role { Id = 1, Name = "Mới" };
        _context.Roles.Add(role);

        await _context.SaveChangesAsync(CancellationToken.None);

        role.CreatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.Now);
        role.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.Now);
        var createdAt = role.CreatedAt;
        var updatedAt = role.UpdatedAt;

        await Task.Delay(20);
        role.Name = "Đã sửa";
        await _context.SaveChangesAsync(CancellationToken.None);

        role.CreatedAt.Should().Be(createdAt);
        role.UpdatedAt.Should().BeAfter(updatedAt);

        // CreatedAt gán sẵn khi thêm thì được giữ nguyên
        var fixedDate = new DateTime(2020, 1, 1);
        var other = new Role { Id = 2, Name = "Cũ", CreatedAt = fixedDate };
        _context.Roles.Add(other);
        await _context.SaveChangesAsync(CancellationToken.None);
        other.CreatedAt.Should().Be(fixedDate);
    }

    // RBAC-UT-126 [BUG-RBAC-07]
    [Fact]
    public async Task SaveChanges_LoiLuu_KhongGhiGiaTriNhayCamRaConsole()
    {
        _context.Users.Add(new User { Id = 1, Username = "u1", Email = "u1@x.com" });
        await _context.SaveChangesAsync(CancellationToken.None);

        // Context khác thêm trùng khoá -> InMemory ném lỗi khi lưu
        await using var other = NewContext();
        other.Users.Add(new User
        {
            Id = 1, Username = "u1-dup", Email = "dup@x.com",
            PasswordHash = "SECRET-HASH-123", PasswordResetToken = "SECRET-TOKEN-456",
        });

        var originalOut = Console.Out;
        var captured = new StringWriter();
        Console.SetOut(captured);
        try
        {
            var act = () => other.SaveChangesAsync(CancellationToken.None);
            await act.Should().ThrowAsync<Exception>();
        }
        finally
        {
            Console.SetOut(originalOut);
        }

        var log = captured.ToString();
        log.Should().NotContain("SECRET-HASH-123");
        log.Should().NotContain("SECRET-TOKEN-456");
    }
}
