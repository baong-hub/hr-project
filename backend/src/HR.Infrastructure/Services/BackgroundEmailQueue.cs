using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace HR.Infrastructure.Services;

public sealed record QueuedEmail(string ToEmail, string Subject, string HtmlBody);

/// <summary>Hàng đợi email trong bộ nhớ (singleton). <see cref="QueuedEmailSenderService"/> đọc và gửi.</summary>
public sealed class BackgroundEmailQueue : IBackgroundEmailQueue
{
    private readonly Channel<QueuedEmail> _channel = Channel.CreateBounded<QueuedEmail>(
        new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public ChannelReader<QueuedEmail> Reader => _channel.Reader;

    public ValueTask QueueEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
    {
        // TryWrite không chặn: kênh DropOldest luôn nhận được mục mới
        _channel.Writer.TryWrite(new QueuedEmail(toEmail, subject, htmlBody));
        return ValueTask.CompletedTask;
    }
}

/// <summary>Tiến trình nền gửi các email trong <see cref="BackgroundEmailQueue"/> qua <see cref="IEmailService"/>.</summary>
public sealed class QueuedEmailSenderService(
    BackgroundEmailQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<QueuedEmailSenderService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var mail in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var emailService = scope.ServiceProvider.GetRequiredService<IEmailService>();
                    await emailService.SendEmailAsync(mail.ToEmail, mail.Subject, mail.HtmlBody, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Gửi email nền tới {Email} thất bại", mail.ToEmail);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
