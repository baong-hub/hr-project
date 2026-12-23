using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.LogActivities.Jobs;
using HR.Domain.Entities;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HR.UnitTests.LogActivities;

/// <summary>Kiểm thử job dọn log: log hoạt động quá 90 ngày, log trực tuyến quá 30 ngày.</summary>
public class CleanOldLogActivitiesJobTests : IDisposable
{
    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private void AddLog(int id, DateTime createdAt) =>
        _context.LogActivities.Add(new LogActivity { Id = id, ModuleName = "jobs", Action = "VIEW", CreatedAt = createdAt, UpdatedAt = createdAt });

    private void AddPresence(int id, DateTime loginTime) =>
        _context.UserPresenceLogs.Add(new UserPresenceLog { Id = id, UserId = 1, LoginTime = loginTime, LogoutTime = loginTime.AddHours(1), TabCount = 1 });

    private Task RunAsync()
    {
        _context.SaveChanges();
        _context.ChangeTracker.Clear();
        return new CleanOldLogActivitiesJob(_context).CleanLogsAsync();
    }

    // LOG-UT-053
    [Fact]
    public async Task CleanLogsAsync_LogQua90Ngay_BiXoa()
    {
        AddLog(1, DateTime.Now.AddDays(-91));
        AddLog(2, DateTime.Now.AddDays(-89));

        await RunAsync();

        (await _context.LogActivities.Select(x => x.Id).ToListAsync()).Should().Equal(2);
    }

    // LOG-UT-054
    [Fact]
    public async Task CleanLogsAsync_LogTrucTuyenQua30Ngay_BiXoa()
    {
        AddPresence(1, DateTime.Now.AddDays(-31));
        AddPresence(2, DateTime.Now.AddDays(-29));

        await RunAsync();

        (await _context.UserPresenceLogs.Select(x => x.Id).ToListAsync()).Should().Equal(2);
    }

    // LOG-UT-055
    [Fact]
    public async Task CleanLogsAsync_KhongCoGiDeXoa_KhongGoiSaveChanges()
    {
        AddLog(1, DateTime.Now.AddDays(-1));
        AddLog(2, DateTime.Now);
        AddPresence(1, DateTime.Now.AddDays(-2));

        _context.SaveChanges();
        _context.ChangeTracker.Clear();
        var saves = 0;
        _context.SavingChanges += (_, _) => saves++;

        await new CleanOldLogActivitiesJob(_context).CleanLogsAsync();

        saves.Should().Be(0);
        (await _context.LogActivities.CountAsync()).Should().Be(2);
        (await _context.UserPresenceLogs.CountAsync()).Should().Be(1);
    }
}
