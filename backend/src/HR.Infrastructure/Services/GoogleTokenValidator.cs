using Google.Apis.Auth;
using HR.Application.Common.Exceptions;
using HR.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace HR.Infrastructure.Services;

public class GoogleTokenValidator(
    IConfiguration configuration,
    ILogger<GoogleTokenValidator> logger) : IGoogleTokenValidator
{
    private static readonly HashSet<string> ValidIssuers = new(StringComparer.OrdinalIgnoreCase)
    {
        "accounts.google.com",
        "https://accounts.google.com"
    };

    public async Task<GoogleTokenPayload> ValidateAsync(string idToken, CancellationToken cancellationToken = default)
    {
        var clientIds = GetConfiguredClientIds();
        if (clientIds.Count == 0)
        {
            logger.LogError("Google ClientId chưa được cấu hình (Google:ClientId hoặc GOOGLE_CLIENT_ID).");
            throw new UnauthorizedException("GOOGLE_AUTH_FAILED", "Google OAuth chưa được cấu hình trên máy chủ.");
        }

        try
        {
            var settings = new GoogleJsonWebSignature.ValidationSettings
            {
                Audience = clientIds
            };

            var payload = await GoogleJsonWebSignature.ValidateAsync(idToken.Trim(), settings);

            if (string.IsNullOrWhiteSpace(payload.Issuer) || !ValidIssuers.Contains(payload.Issuer))
            {
                logger.LogWarning("Google token issuer không hợp lệ: {Issuer}", payload.Issuer);
                throw new UnauthorizedException("GOOGLE_AUTH_FAILED", "Google Token có issuer không hợp lệ.");
            }

            if (string.IsNullOrWhiteSpace(payload.Email))
            {
                throw new UnauthorizedException("INVALID_GOOGLE_TOKEN", "Không tìm thấy thông tin email đã xác thực từ Google.");
            }

            return new GoogleTokenPayload(
                Email: payload.Email.Trim().ToLowerInvariant(),
                EmailVerified: payload.EmailVerified,
                Name: payload.Name,
                Picture: payload.Picture,
                Audience: payload.Audience?.ToString() ?? string.Empty,
                Issuer: payload.Issuer);
        }
        catch (UnauthorizedException)
        {
            throw;
        }
        catch (InvalidJwtException ex)
        {
            logger.LogWarning(ex, "Google token không hợp lệ hoặc sai audience/hết hạn.");
            throw new UnauthorizedException("GOOGLE_AUTH_FAILED", "Google Token không hợp lệ hoặc đã hết hạn.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Lỗi xác thực Google token.");
            throw new UnauthorizedException("GOOGLE_AUTH_FAILED", "Lỗi xác thực với Google. Vui lòng thử lại.");
        }
    }

    private List<string> GetConfiguredClientIds()
    {
        var raw = configuration["Google:ClientId"];
        if (string.IsNullOrWhiteSpace(raw))
            raw = configuration["GOOGLE_CLIENT_ID"];

        if (string.IsNullOrWhiteSpace(raw))
            return [];

        return raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }
}
