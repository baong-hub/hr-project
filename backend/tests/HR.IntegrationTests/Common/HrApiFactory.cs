using System;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using HR.Application.Common.Helpers;
using HR.Application.Common.Interfaces;
using Microsoft.Extensions.DependencyInjection.Extensions;
using HR.Infrastructure.Persistence;
using HR.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.MySql;
using Xunit;

namespace HR.IntegrationTests.Common;

/// <summary>All integration test classes share one API host and one MySQL container (tests run sequentially).</summary>
[CollectionDefinition(Name)]
public class IntegrationTestCollection : ICollectionFixture<HrApiFactory>
{
    public const string Name = "HR API integration tests";
}

/// <summary>
/// Hosts the real API (Program.cs: migrations, DataSeeder, real ICurrentUserService and [RequirePermission])
/// against a MySQL Testcontainer. Requests are authenticated per request via <see cref="TestAuthHandler"/>
/// (header <see cref="TestAuthHandler.UserHeader"/>); requests without it go through the real JWT bearer handler.
/// </summary>
public class HrApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string SelectorScheme = "TestOrJwt";

    private readonly MySqlContainer _mysqlContainer = new MySqlBuilder()
        .WithDatabase("hr_integration_tests")
        .WithUsername("hr_test")
        .WithPassword("hr_test_password")
        .Build();

    public async Task InitializeAsync()
    {
        await _mysqlContainer.StartAsync();

        // Accessing Services builds and starts the host, which runs Program.cs' migration + DataSeeder.
        await TestDatabaseHelper.EnsureReferenceDataAsync(Services);
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _mysqlContainer.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");

        // Self-contained config: do not depend on a developer's appsettings.Development.json / .env.
        builder.UseSetting("ConnectionStrings:DefaultConnection", _mysqlContainer.GetConnectionString());
        builder.UseSetting("Jwt:Key", "integration-tests-jwt-signing-key-0123456789abcdef");
        builder.UseSetting("Security:EncryptionKey", "integration-tests-encryption-key-0123456789abcdef");
        builder.UseSetting("Payment:WebhookSecret", "integration-tests-payment-webhook-secret-0123456789");

        builder.ConfigureTestServices(services =>
        {
            // The background worker mutates jobs/users on a timer; keep test data deterministic.
            var worker = services.Where(d => d.ImplementationType == typeof(HRBackgroundWorkerService)).ToList();
            foreach (var descriptor in worker) services.Remove(descriptor);

            // Không gọi Google thật: token giả theo quy ước của FakeGoogleTokenValidator
            services.RemoveAll<IGoogleTokenValidator>();
            services.AddScoped<IGoogleTokenValidator, FakeGoogleTokenValidator>();

            services.AddAuthentication(options =>
                {
                    options.DefaultScheme = SelectorScheme;
                    options.DefaultAuthenticateScheme = SelectorScheme;
                    options.DefaultChallengeScheme = SelectorScheme;
                    options.DefaultForbidScheme = SelectorScheme;
                })
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.AuthenticationScheme, _ => { })
                .AddPolicyScheme(SelectorScheme, SelectorScheme, options =>
                {
                    options.ForwardDefaultSelector = context =>
                        context.Request.Headers.ContainsKey(TestAuthHandler.UserHeader)
                            ? TestAuthHandler.AuthenticationScheme
                            : JwtBearerDefaults.AuthenticationScheme;
                });
        });
    }

    /// <summary>Wipes business data and re-creates the default company/site. Call at the start of each test.</summary>
    public Task ResetDatabaseAsync() => WithDbAsync(TestDatabaseHelper.ResetDatabaseAsync);

    public async Task WithDbAsync(Func<ApplicationDbContext, Task> action)
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    public async Task<T> WithDbAsync<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    /// <summary>
    /// Builds the identity a real login would produce for this user (see LoginHandler): role name of users.role_id,
    /// min role level over the primary + extra roles, and the role's permission codes as "permission" claims.
    /// </summary>
    public Task<TestUser> GetIdentityAsync(int userId) => WithDbAsync(async db =>
    {
        var user = await db.Users.Include(u => u.Role).AsNoTracking().FirstAsync(u => u.Id == userId);
        var permissions = await db.RolePermissions
            .Where(rp => rp.RoleId == user.RoleId)
            .Select(rp => rp.Permission.Code)
            .ToListAsync();
        var minRoleLevel = await db.GetMinRoleLevelAsync(user, default);

        return new TestUser(user.Id, user.Email, [user.Role.Name], minRoleLevel, permissions);
    });

    /// <summary>Client authenticated as an existing database user, with the claims a real login would issue.</summary>
    public async Task<HttpClient> CreateClientForUserAsync(int userId) => CreateClientAs(await GetIdentityAsync(userId));

    public HttpClient CreateClientAs(TestUser user)
    {
        var client = CreateClient();
        user.ApplyTo(client.DefaultRequestHeaders);
        return client;
    }

    /// <summary>Client without credentials.</summary>
    public HttpClient CreateAnonymousClient() => CreateClient();
}
