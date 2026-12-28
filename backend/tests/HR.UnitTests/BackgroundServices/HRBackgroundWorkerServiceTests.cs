using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using HR.Application.Common.Interfaces;
using HR.Domain.Entities;
using HR.Domain.Enums;
using HR.Domain.Rules;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace HR.UnitTests.BackgroundServices;

/// <summary>
/// INTG-UT-033..040: HRBackgroundWorkerService — hạ cấp gói hết hạn, dọn token, cô lập lỗi từng bước,
/// dọn log mỗi ngày một lần, dừng khi huỷ. Các bước private được gọi qua reflection (không sửa mã nguồn).
/// </summary>
public class HRBackgroundWorkerServiceTests : IDisposable
{
    private readonly DbContextOptions<ApplicationDbContext> _options = new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase($"HR_Worker_{Guid.NewGuid():N}").Options;
    private readonly IJobExpiryService _jobExpiry = Substitute.For<IJobExpiryService>();
    private readonly IJobOfferExpiryService _offerExpiry = Substitute.For<IJobOfferExpiryService>();
    private readonly IInterviewReminderService _reminder = Substitute.For<IInterviewReminderService>();
    private readonly WorkerLogger _logger = new();
    private readonly ServiceProvider _provider;

    public HRBackgroundWorkerServiceTests()
    {
        var services = new ServiceCollection();
        services.AddScoped<IApplicationDbContext>(_ => new ApplicationDbContext(_options));
        services.AddSingleton(_jobExpiry);
        services.AddSingleton(_offerExpiry);
        services.AddSingleton(_reminder);
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        using var ctx = NewContext();
        ctx.Database.EnsureDeleted();
    }

    private ApplicationDbContext NewContext() => new(_options);

    private HRBackgroundWorkerService CreateWorker() =>
        new(_provider.GetRequiredService<IServiceScopeFactory>(), _logger);

    private static Task InvokePrivate(HRBackgroundWorkerService worker, string method, params object[] args) =>
        (Task)typeof(HRBackgroundWorkerService)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(worker, args)!;

    private static Task InvokeExecute(HRBackgroundWorkerService worker, CancellationToken token) =>
        InvokePrivate(worker, "ExecuteAsync", token);

    private async Task RunSubscriptionStep()
    {
        using var ctx = NewContext();
        await InvokePrivate(CreateWorker(), "ProcessExpiredSubscriptionsAsync", ctx, CancellationToken.None);
    }

    private async Task RunTokenCleanupStep()
    {
        using var ctx = NewContext();
        await InvokePrivate(CreateWorker(), "ProcessTokenCleanupAsync", ctx, CancellationToken.None);
    }

    private static CompanySubscription Sub(int id, SubscriptionPlan plan, DateTime endDate, DateTime? deletedAt = null) => new()
    {
        Id = id, CompanyId = id, PlanName = plan, MaxJobs = 99, MaxCvViews = 999, MaxRecruiters = 9, AiScreening = true,
        StartDate = endDate.AddMonths(-1), EndDate = endDate, DeletedAt = deletedAt
    };

    private void Seed(Action<ApplicationDbContext> seed)
    {
        using var ctx = NewContext();
        seed(ctx);
        ctx.SaveChanges();
    }

    // ===================== Gói dịch vụ =====================

    [Fact]
    public async Task ProcessExpiredSubscriptions_GoiHetHan_HaVeFreeVoiHanMucFree()
    {
        Seed(ctx => ctx.CompanySubscriptions.Add(Sub(1, SubscriptionPlan.PRO, DateTime.Today.AddDays(-1))));

        await RunSubscriptionStep();

        using var ctx = NewContext();
        var sub = ctx.CompanySubscriptions.Single(s => s.Id == 1);
        var free = SubscriptionPlanCatalog.Free;
        sub.PlanName.Should().Be(SubscriptionPlan.FREE);
        sub.MaxJobs.Should().Be(free.MaxJobs);
        sub.MaxCvViews.Should().Be(free.MaxCvViews);
        sub.MaxRecruiters.Should().Be(free.MaxRecruiters);
        sub.AiScreening.Should().Be(free.AiScreening);
    }

    [Fact]
    public async Task ProcessExpiredSubscriptions_HetHanHomNay_ChuaHaCap()
    {
        Seed(ctx => ctx.CompanySubscriptions.Add(Sub(1, SubscriptionPlan.PRO, DateTime.Today)));

        await RunSubscriptionStep();

        using var ctx = NewContext();
        var sub = ctx.CompanySubscriptions.Single(s => s.Id == 1);
        sub.PlanName.Should().Be(SubscriptionPlan.PRO);
        sub.MaxJobs.Should().Be(99);
        sub.AiScreening.Should().BeTrue();
    }

    [Fact]
    public async Task ProcessExpiredSubscriptions_GoiFreeHoacDaXoa_BoQua()
    {
        Seed(ctx => ctx.CompanySubscriptions.AddRange(
            Sub(1, SubscriptionPlan.FREE, DateTime.Today.AddDays(-10)),
            Sub(2, SubscriptionPlan.PRO, DateTime.Today.AddDays(-10), deletedAt: DateTime.Now.AddDays(-1))));

        await RunSubscriptionStep();

        using var ctx = NewContext();
        var subs = ctx.CompanySubscriptions.IgnoreQueryFilters().OrderBy(s => s.Id).ToList();
        subs[0].PlanName.Should().Be(SubscriptionPlan.FREE);
        subs[0].MaxJobs.Should().Be(99, "gói FREE hết hạn không bị ghi đè hạn mức");
        subs[1].PlanName.Should().Be(SubscriptionPlan.PRO);
        subs[1].MaxJobs.Should().Be(99);
        subs[1].AiScreening.Should().BeTrue();
    }

    // ===================== Dọn token =====================

    [Fact]
    public async Task ProcessTokenCleanup_XoaTokenThuHoiVaHetHanQua7Ngay()
    {
        var now = DateTime.UtcNow;
        Seed(ctx => ctx.RefreshTokens.AddRange(
            new RefreshToken { Id = 1, UserId = 1, Token = "revoked", ExpiresAt = now.AddDays(5), IsRevoked = true },
            new RefreshToken { Id = 2, UserId = 1, Token = "expired8", ExpiresAt = now.AddDays(-8) },
            new RefreshToken { Id = 3, UserId = 1, Token = "expired3", ExpiresAt = now.AddDays(-3) },
            new RefreshToken { Id = 4, UserId = 1, Token = "valid", ExpiresAt = now.AddDays(7) }));

        await RunTokenCleanupStep();

        using var ctx = NewContext();
        ctx.RefreshTokens.Select(t => t.Token).ToList().Should().BeEquivalentTo(new[] { "expired3", "valid" });
    }

    [Fact]
    public async Task ProcessTokenCleanup_XoaTokenDatLaiMatKhauHetHan()
    {
        var now = DateTime.UtcNow;
        Seed(ctx => ctx.Users.AddRange(
            new User { Id = 1, Username = "a", Email = "a@hr.vn", RoleId = 1, PasswordResetToken = "tokA", PasswordResetTokenExpiresAt = now.AddMinutes(-1) },
            new User { Id = 2, Username = "b", Email = "b@hr.vn", RoleId = 1, PasswordResetToken = "tokB", PasswordResetTokenExpiresAt = now.AddMinutes(30) }));

        await RunTokenCleanupStep();

        using var ctx = NewContext();
        var a = ctx.Users.Single(u => u.Id == 1);
        var b = ctx.Users.Single(u => u.Id == 2);
        a.PasswordResetToken.Should().BeNull();
        a.PasswordResetTokenExpiresAt.Should().BeNull();
        b.PasswordResetToken.Should().Be("tokB");
        b.PasswordResetTokenExpiresAt.Should().BeCloseTo(now.AddMinutes(30), TimeSpan.FromSeconds(1));
    }

    // ===================== Vòng lặp ExecuteAsync =====================

    private static LogActivity OldLog(int id) => new()
    {
        Id = id, ModuleName = "TEST", Action = "CREATE", CreatedAt = DateTime.Now.AddDays(-100)
    };

    private bool LogExists(int id)
    {
        using var ctx = NewContext();
        return ctx.LogActivities.Any(l => l.Id == id);
    }

    private bool TokenExists(int id)
    {
        using var ctx = NewContext();
        return ctx.RefreshTokens.Any(t => t.Id == id);
    }

    private static async Task WaitUntil(Func<bool> condition, string because, int timeoutMs = 20000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Hết thời gian chờ: {because}");
            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task ExecuteAsync_MotBuocLoi_CacBuocSauVanChay()
    {
        _jobExpiry.CloseExpiredJobsAsync(Arg.Any<CancellationToken>())
            .Returns<Task<int>>(_ => throw new InvalidOperationException("job expiry hỏng"));
        Seed(ctx =>
        {
            ctx.CompanySubscriptions.Add(Sub(1, SubscriptionPlan.PRO, DateTime.Today.AddDays(-1)));
            ctx.RefreshTokens.Add(new RefreshToken { Id = 1, UserId = 1, Token = "revoked", ExpiresAt = DateTime.UtcNow.AddDays(1), IsRevoked = true });
            ctx.LogActivities.Add(OldLog(1));
        });
        using var cts = new CancellationTokenSource();
        var worker = CreateWorker();

        var run = InvokeExecute(worker, cts.Token);
        await WaitUntil(() => !LogExists(1), "bước dọn log (bước cuối của vòng lặp) chạy xong");
        cts.Cancel();
        await run;

        await _jobExpiry.Received(1).CloseExpiredJobsAsync(Arg.Any<CancellationToken>());
        await _offerExpiry.Received(1).ExpireOverdueOffersAsync(Arg.Any<CancellationToken>());
        await _reminder.Received(1).SendUpcomingInterviewRemindersAsync(Arg.Any<CancellationToken>());
        TokenExists(1).Should().BeFalse("bước dọn token vẫn chạy");
        using (var ctx = NewContext())
            ctx.CompanySubscriptions.Single().PlanName.Should().Be(SubscriptionPlan.FREE, "bước gói dịch vụ vẫn chạy");
        _logger.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException);
    }

    [Fact]
    public async Task ExecuteAsync_DonLogCu_ChiChayMotLanMoiNgay()
    {
        var worker = CreateWorker();

        // Lượt 1: dọn log cũ
        Seed(ctx => ctx.LogActivities.Add(OldLog(1)));
        using (var cts1 = new CancellationTokenSource())
        {
            var run1 = InvokeExecute(worker, cts1.Token);
            await WaitUntil(() => !LogExists(1), "lượt 1 dọn log");
            cts1.Cancel();
            await run1;
        }

        // Lượt 2 trong cùng ngày (cùng instance): các bước khác chạy, dọn log thì không
        Seed(ctx =>
        {
            ctx.LogActivities.Add(OldLog(2));
            ctx.RefreshTokens.Add(new RefreshToken { Id = 9, UserId = 1, Token = "revoked", ExpiresAt = DateTime.UtcNow.AddDays(1), IsRevoked = true });
        });
        using (var cts2 = new CancellationTokenSource())
        {
            var run2 = InvokeExecute(worker, cts2.Token);
            await WaitUntil(() => !TokenExists(9), "lượt 2 dọn token");
            await Task.Delay(500);   // đủ thời gian nếu bước dọn log (ngay sau dọn token) có chạy
            cts2.Cancel();
            await run2;
        }

        LogExists(2).Should().BeTrue("dọn log chỉ chạy một lần mỗi ngày");
        await _reminder.Received(2).SendUpcomingInterviewRemindersAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_HuyKhiDangCho_DungKhongNemLoi()
    {
        using var cts = new CancellationTokenSource();
        var worker = CreateWorker();
        Seed(ctx => ctx.RefreshTokens.Add(new RefreshToken { Id = 1, UserId = 1, Token = "revoked", ExpiresAt = DateTime.UtcNow.AddDays(1), IsRevoked = true }));

        var run = InvokeExecute(worker, cts.Token);
        await WaitUntil(() => !TokenExists(1), "vòng lặp đầu chạy xong");
        await Task.Delay(300);   // vào thời gian chờ 15 phút
        cts.Cancel();

        var act = async () => await run.WaitAsync(TimeSpan.FromSeconds(5));
        await act.Should().NotThrowAsync();
        run.IsCompletedSuccessfully.Should().BeTrue();
        _logger.Entries.Should().Contain(e => e.Message.Contains("is stopping"));
    }

    private sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);

    private sealed class WorkerLogger : ILogger<HRBackgroundWorkerService>
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();
        public LogEntry[] Entries => _entries.ToArray();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _entries.Enqueue(new LogEntry(logLevel, formatter(state, exception), exception));
    }
}
