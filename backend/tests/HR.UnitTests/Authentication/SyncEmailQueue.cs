using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;

namespace HR.UnitTests.Authentication;

/// <summary>
/// Hàng đợi email đồng bộ cho unit test: chuyển thẳng sang <see cref="IEmailService"/> substitute
/// để các test cũ vẫn kiểm được nội dung mail đã gửi.
/// </summary>
internal sealed class SyncEmailQueue(IEmailService emailService) : IBackgroundEmailQueue
{
    public async ValueTask QueueEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
        => await emailService.SendEmailAsync(toEmail, subject, htmlBody, cancellationToken);
}
