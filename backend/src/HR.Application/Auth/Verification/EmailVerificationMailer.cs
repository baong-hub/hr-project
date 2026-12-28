using System;
using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Interfaces;
using HR.Application.Common.Security;
using HR.Domain.Entities;
using Microsoft.Extensions.Configuration;

namespace HR.Application.Auth.Verification;

/// <summary>
/// Cấp mã xác thực email và gửi thư xác thực. Dùng chung cho đăng ký (ứng viên / nhà tuyển dụng)
/// và "gửi lại email xác thực" để cả ba luồng phát cùng một loại liên kết.
/// </summary>
public static class EmailVerificationMailer
{
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromHours(24);

    /// <summary>
    /// Sinh mã mới, lưu SHA-256 của mã vào user (chưa SaveChanges) và trả về mã gốc để đưa vào liên kết.
    /// </summary>
    public static string IssueToken(User user)
    {
        var token = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        user.EmailVerificationToken = TokenHasher.Hash(token);
        user.EmailVerificationTokenExpiresAt = DateTime.UtcNow.Add(TokenLifetime);
        return token;
    }

    /// <summary>Đưa thư xác thực vào hàng đợi gửi nền (không chờ SMTP).</summary>
    public static Task QueueAsync(
        IBackgroundEmailQueue emailQueue,
        IConfiguration configuration,
        User user,
        string token,
        CancellationToken cancellationToken)
    {
        var frontendBaseUrl = (configuration["Frontend:BaseUrl"] ?? configuration["FRONTEND_URL"] ?? "http://localhost:5173").TrimEnd('/');
        var verifyUrl = $"{frontendBaseUrl}/auth/verify-email?token={token}";
        // Chỉ thoát ký tự HTML đặc biệt; giữ nguyên chữ tiếng Việt (HtmlEncode đổi "ù" thành &#249;)
        var displayName = (user.FullName ?? user.Username ?? string.Empty)
            .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        var body = $@"
            <div style=""font-family: Arial, sans-serif; max-width: 600px; margin: 0 auto; padding: 20px; border: 1px solid #e2e8f0; border-radius: 8px;"">
                <h2 style=""color: #2563eb;"">Xác Thực Địa Chỉ Email - HR Portal</h2>
                <p>Xin chào <strong>{displayName}</strong>,</p>
                <p>Cảm ơn bạn đã đăng ký tài khoản trên nền tảng tuyển dụng HR Portal. Vui lòng bấm vào nút bên dưới để kích hoạt và xác thực địa chỉ email của bạn:</p>
                <div style=""text-align: center; margin: 30px 0;"">
                    <a href=""{verifyUrl}"" style=""background-color: #2563eb; color: #ffffff; padding: 12px 24px; text-decoration: none; border-radius: 6px; font-weight: bold; display: inline-block;"">Xác Thực Email Ngay</a>
                </div>
                <p style=""color: #64748b; font-size: 13px;"">Liên kết này có hiệu lực trong vòng 24 giờ. Nếu bạn không thực hiện đăng ký tài khoản này, vui lòng bỏ qua email.</p>
            </div>";

        return emailQueue.QueueEmailAsync(user.Email, "[HR Portal] Xác thực tài khoản của bạn", body, cancellationToken).AsTask();
    }
}
