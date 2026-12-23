using System.Threading;
using System.Threading.Tasks;

namespace HR.Application.Common.Interfaces;

/// <summary>
/// Hàng đợi gửi email nền: handler đưa mail vào hàng đợi và trả về ngay, không chờ SMTP.
/// Dùng cho các luồng nhạy cảm về thời gian phản hồi (quên mật khẩu, gửi lại xác thực) để
/// không dò được email có tồn tại hay không qua độ trễ (BUG-AUTH-04).
/// </summary>
public interface IBackgroundEmailQueue
{
    ValueTask QueueEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default);
}
