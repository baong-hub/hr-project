namespace HR.Application.Common.Interfaces;

public record GoogleTokenPayload(
    string Email,
    bool EmailVerified,
    string? Name,
    string? Picture,
    string Audience,
    string Issuer);

public interface IGoogleTokenValidator
{
    Task<GoogleTokenPayload> ValidateAsync(string idToken, CancellationToken cancellationToken = default);
}
