using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace HR.IntegrationTests.Common;

/// <summary>
/// Identity a test request runs as. Mirrors the claims that <c>LoginHandler</c> + <c>JwtService</c> put in a real
/// access token: NameIdentifier = user id, Name = email, Role = role name(s), "minRoleLevel", "siteId",
/// "allowedSites", one "permission" claim per role permission code and (optionally) "accountType".
/// Build one from the database with <see cref="HrApiFactory.GetIdentityAsync"/> rather than by hand,
/// so permissions come from the role permissions seeded by the app's own DataSeeder.
/// </summary>
public sealed record TestUser(
    int UserId,
    string Email,
    IReadOnlyList<string> Roles,
    int MinRoleLevel,
    IReadOnlyList<string> Permissions,
    int SiteId = 0,
    string? AccountType = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Header values must be ASCII, role names are Vietnamese: the identity travels as base64(JSON).</summary>
    public string ToHeaderValue() =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this, JsonOptions)));

    public static TestUser FromHeaderValue(string value) =>
        JsonSerializer.Deserialize<TestUser>(Encoding.UTF8.GetString(Convert.FromBase64String(value)), JsonOptions)
        ?? throw new InvalidOperationException($"Invalid {TestAuthHandler.UserHeader} header.");

    public void ApplyTo(HttpRequestHeaders headers)
    {
        headers.Remove(TestAuthHandler.UserHeader);
        headers.Add(TestAuthHandler.UserHeader, ToHeaderValue());
    }

    public IEnumerable<Claim> ToClaims()
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, UserId.ToString()),
            new(ClaimTypes.Name, Email),
            new("siteId", SiteId.ToString()),
            new("allowedSites", string.Empty),
            new("minRoleLevel", MinRoleLevel.ToString()),
        };

        if (!string.IsNullOrEmpty(AccountType))
        {
            claims.Add(new Claim("accountType", AccountType));
        }

        claims.AddRange(Roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(Permissions.Select(p => new Claim("permission", p)));
        return claims;
    }
}

/// <summary>
/// Authenticates a request as the <see cref="TestUser"/> carried in the <see cref="UserHeader"/> header.
/// Requests without the header are not handled here (the factory forwards them to the real JWT bearer scheme),
/// so they stay anonymous unless they carry a real access token.
/// </summary>
public class TestAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string AuthenticationScheme = "Test";
    public const string UserHeader = "X-Test-User";

    public TestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(UserHeader, out var headerValue) || string.IsNullOrWhiteSpace(headerValue))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        TestUser user;
        try
        {
            user = TestUser.FromHeaderValue(headerValue.ToString());
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException)
        {
            return Task.FromResult(AuthenticateResult.Fail(ex));
        }

        var identity = new ClaimsIdentity(user.ToClaims(), AuthenticationScheme);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), AuthenticationScheme);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
