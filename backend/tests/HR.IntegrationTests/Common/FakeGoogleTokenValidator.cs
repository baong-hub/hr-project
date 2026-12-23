using System.Threading;
using System.Threading.Tasks;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;

namespace HR.IntegrationTests.Common;

/// <summary>
/// Thay <c>GoogleTokenValidator</c> thật (gọi mạng tới Google) trong integration test.
/// Quy ước token:
/// <list type="bullet">
/// <item><c>google-ok|email|họ tên|avatar</c> → payload hợp lệ, email đã xác thực (họ tên, avatar có thể bỏ trống).</item>
/// <item>Mọi token khác (vd. <see cref="WrongAudienceToken"/>) → <c>401 GOOGLE_AUTH_FAILED</c>, giống validator thật khi
/// chữ ký/aud/iss/hạn không hợp lệ.</item>
/// </list>
/// </summary>
public class FakeGoogleTokenValidator : IGoogleTokenValidator
{
    public const string WrongAudienceToken = "google-wrong-aud";

    public static string ValidToken(string email, string? fullName = null, string? avatarUrl = null) =>
        $"google-ok|{email}|{fullName}|{avatarUrl}";

    public Task<GoogleTokenPayload> ValidateAsync(string idToken, CancellationToken cancellationToken = default)
    {
        var parts = idToken.Split('|');
        if (parts.Length != 4 || parts[0] != "google-ok")
        {
            throw new UnauthorizedException("GOOGLE_AUTH_FAILED", "Google Token không hợp lệ hoặc đã hết hạn.");
        }

        return Task.FromResult(new GoogleTokenPayload(
            Email: parts[1],
            EmailVerified: true,
            Name: string.IsNullOrEmpty(parts[2]) ? null : parts[2],
            Picture: string.IsNullOrEmpty(parts[3]) ? null : parts[3],
            Audience: "integration-tests-client-id",
            Issuer: "https://accounts.google.com"));
    }
}
