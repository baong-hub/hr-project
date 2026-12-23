using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HR.UnitTests.Notifications;

/// <summary>DbContext InMemory đếm số lần SaveChangesAsync, có thể cấu hình ném lỗi khi lưu.</summary>
internal sealed class NotificationTestDb(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
{
    public int SaveCount { get; private set; }
    public Exception? ThrowOnSave { get; set; }

    public static NotificationTestDb Create() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveCount++;
        if (ThrowOnSave != null) throw ThrowOnSave;
        return base.SaveChangesAsync(cancellationToken);
    }
}
