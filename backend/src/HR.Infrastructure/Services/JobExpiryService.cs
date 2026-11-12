using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using HR.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HR.Infrastructure.Services;

/// <summary>Chuyển các tin đã quá hạn nộp hồ sơ sang EXPIRED (gọi định kỳ từ HRBackgroundWorkerService).</summary>
public class JobExpiryService(
    IApplicationDbContext context,
    ILogger<JobExpiryService> logger) : IJobExpiryService
{
    public async Task<int> CloseExpiredJobsAsync(CancellationToken cancellationToken = default)
    {
        // ExpiredAt là NGÀY hết hạn nộp hồ sơ (00:00): tin vẫn nhận hồ sơ đến hết ngày đó
        var today = DateTime.Today;
        var expiredJobs = await context.Jobs
            .Where(j => j.Status == JobStatus.PUBLISHED
                     && j.ExpiredAt != default
                     && j.ExpiredAt < today
                     && j.DeletedAt == null)
            .ToListAsync(cancellationToken);

        if (expiredJobs.Count == 0) return 0;

        var now = DateTime.Now;
        foreach (var job in expiredJobs)
        {
            job.Status = JobStatus.EXPIRED;
            job.UpdatedAt = now;
        }

        await context.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Đã chuyển {Count} tin tuyển dụng hết hạn sang EXPIRED", expiredJobs.Count);
        return expiredJobs.Count;
    }
}
