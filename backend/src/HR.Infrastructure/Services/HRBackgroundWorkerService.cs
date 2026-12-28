using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using HR.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HR.Infrastructure.Services;

/// <summary>
/// Background worker thay thế Hangfire để xử lý các tác vụ định kỳ của hệ thống:
/// - Tự động cập nhật tin tuyển dụng hết hạn (Job deadline)
/// - Đóng thư mời nhận việc quá hạn phản hồi (Job offer expiry)
/// - Quản lý và hạ cấp gói dịch vụ doanh nghiệp khi hết hạn (Subscription expiration)
/// - Quét lịch phỏng vấn sắp diễn ra để nhắc nhở ứng viên & nhà tuyển dụng
/// - Dọn dẹp token hết hạn / revoked trong cơ sở dữ liệu
/// </summary>
public class HRBackgroundWorkerService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<HRBackgroundWorkerService> _logger;
    private readonly TimeSpan _checkInterval = TimeSpan.FromMinutes(15);

    public HRBackgroundWorkerService(
        IServiceScopeFactory scopeFactory,
        ILogger<HRBackgroundWorkerService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("HRBackgroundWorkerService has started.");

        // Chờ 5 giây sau khi ứng dụng khởi động xong trước khi chạy vòng lặp đầu tiên
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            // Mỗi bước chạy trong scope + try/catch riêng: lỗi ở một bước không làm bỏ qua các bước còn lại
            await RunStepAsync("hết hạn tin tuyển dụng", (sp, ct) => sp.GetRequiredService<IJobExpiryService>().CloseExpiredJobsAsync(ct), stoppingToken);
            await RunStepAsync("hết hạn thư mời nhận việc", (sp, ct) => sp.GetRequiredService<IJobOfferExpiryService>().ExpireOverdueOffersAsync(ct), stoppingToken);
            await RunStepAsync("hết hạn gói dịch vụ", (sp, ct) => ProcessExpiredSubscriptionsAsync(sp.GetRequiredService<IApplicationDbContext>(), ct), stoppingToken);
            await RunStepAsync("nhắc lịch phỏng vấn", (sp, ct) => sp.GetRequiredService<IInterviewReminderService>().SendUpcomingInterviewRemindersAsync(ct), stoppingToken);
            await RunStepAsync("dọn token hết hạn", (sp, ct) => ProcessTokenCleanupAsync(sp.GetRequiredService<IApplicationDbContext>(), ct), stoppingToken);

            // Dọn log hoạt động / log presence cũ: mỗi ngày một lần (trước đây không được lập lịch -> bảng phình mãi)
            if (_lastLogCleanupDate != DateTime.Today)
            {
                await RunStepAsync("dọn log hoạt động cũ",
                    (sp, _) => new HR.Application.LogActivities.Jobs.CleanOldLogActivitiesJob(sp.GetRequiredService<IApplicationDbContext>()).CleanLogsAsync(),
                    stoppingToken);
                _lastLogCleanupDate = DateTime.Today;
            }

            try
            {
                await Task.Delay(_checkInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation("HRBackgroundWorkerService is stopping.");
    }

    private DateTime _lastLogCleanupDate = DateTime.MinValue;

    private async Task RunStepAsync(string name, Func<IServiceProvider, CancellationToken, Task> step, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            await step(scope.ServiceProvider, stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Background worker: lỗi ở bước {Step}.", name);
        }
    }

    private async Task ProcessExpiredSubscriptionsAsync(IApplicationDbContext context, CancellationToken cancellationToken)
    {
        var today = DateTime.Today; // EndDate là cột date: gói còn hiệu lực hết ngày EndDate
        var expiredSubs = await context.CompanySubscriptions
            .Where(s => s.EndDate < today && s.PlanName != SubscriptionPlan.FREE && s.DeletedAt == null)
            .ToListAsync(cancellationToken);

        if (expiredSubs.Any())
        {
            foreach (var sub in expiredSubs)
            {
                var free = HR.Domain.Rules.SubscriptionPlanCatalog.Free;
                sub.PlanName = SubscriptionPlan.FREE;
                sub.MaxJobs = free.MaxJobs;
                sub.MaxCvViews = free.MaxCvViews;
                sub.MaxRecruiters = free.MaxRecruiters;
                sub.AiScreening = free.AiScreening;
            }

            await context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Background Worker: Đã tự động hạ cấp {Count} gói dịch vụ doanh nghiệp đã hết hạn về gói FREE.", expiredSubs.Count);
        }
    }

    private async Task ProcessTokenCleanupAsync(IApplicationDbContext context, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var expiredTokens = await context.RefreshTokens
            .Where(t => t.ExpiresAt < now.AddDays(-7) || t.IsRevoked)
            .ToListAsync(cancellationToken);

        if (expiredTokens.Any())
        {
            context.RefreshTokens.RemoveRange(expiredTokens);
            await context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Background Worker: Đã dọn dẹp {Count} Refresh Token hết hạn hoặc đã thu hồi.", expiredTokens.Count);
        }

        var expiredUsers = await context.Users
            .Where(u => u.PasswordResetTokenExpiresAt.HasValue && u.PasswordResetTokenExpiresAt.Value < now)
            .ToListAsync(cancellationToken);

        if (expiredUsers.Any())
        {
            foreach (var u in expiredUsers)
            {
                u.PasswordResetToken = null;
                u.PasswordResetTokenExpiresAt = null;
            }

            await context.SaveChangesAsync(cancellationToken);
        }
    }
}
