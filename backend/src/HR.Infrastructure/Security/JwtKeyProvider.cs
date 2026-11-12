using System.Text;
using Microsoft.Extensions.Configuration;

namespace HR.Infrastructure.Security;

public static class JwtKeyProvider
{
    /// <summary>
    /// Khóa ký JWT từ cấu hình (Jwt:Key hoặc biến môi trường JWT_KEY).
    /// Không có khóa mặc định hard-code: nếu thiếu, ai đọc được source code cũng tự ký được token Admin.
    /// </summary>
    public static byte[] GetSigningKey(IConfiguration configuration)
    {
        var secretKey = new[] { configuration["Jwt:Key"], configuration["JWT_KEY"] }
            .FirstOrDefault(k => !string.IsNullOrWhiteSpace(k) && !k.Contains("REDACTED"));

        if (secretKey == null || Encoding.UTF8.GetByteCount(secretKey) < 32)
        {
            throw new InvalidOperationException(
                "JWT signing key chưa được cấu hình hoặc quá ngắn (tối thiểu 32 byte). Đặt Jwt:Key hoặc biến môi trường JWT_KEY.");
        }

        return Encoding.UTF8.GetBytes(secretKey);
    }
}
