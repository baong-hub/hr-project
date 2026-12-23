using System.Security.Cryptography;
using System.Text;

namespace HR.Application.Common.Security;

/// <summary>
/// [BUG-AUTH-03] Token một lần (đặt lại mật khẩu, xác thực email) chỉ lưu dạng SHA-256 trong DB:
/// lộ bảng users không đủ để chiếm tài khoản. Token gốc chỉ nằm trong email gửi người dùng.
/// </summary>
public static class TokenHasher
{
    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>So sánh thời gian hằng giữa token người dùng gửi và giá trị băm đang lưu.</summary>
    public static bool Matches(string? storedHash, string? token)
    {
        if (string.IsNullOrEmpty(storedHash) || string.IsNullOrEmpty(token)) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Hash(token)),
            Encoding.ASCII.GetBytes(storedHash));
    }
}
