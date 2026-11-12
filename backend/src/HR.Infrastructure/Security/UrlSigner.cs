using System.Security.Cryptography;
using System.Text;
using HR.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;

namespace HR.Infrastructure.Security;

public class UrlSigner : IUrlSigner
{
    private readonly byte[] _key;

    public UrlSigner(IConfiguration configuration)
    {
        // Khóa riêng cho việc ký URL, dẫn xuất từ khóa JWT (không dùng trực tiếp cùng một khóa cho 2 mục đích)
        _key = HMACSHA256.HashData(JwtKeyProvider.GetSigningKey(configuration), "hr-portal:url-signing"u8);
    }

    public string Sign(string purpose, int id)
    {
        var mac = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{purpose}:{id}"));
        return Convert.ToHexString(mac, 0, 16).ToLowerInvariant();
    }

    public bool Verify(string purpose, int id, string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(Sign(purpose, id)),
            Encoding.UTF8.GetBytes(token.Trim().ToLowerInvariant()));
    }
}
